// SPDX-License-Identifier: GPL-2.0-or-later
// The NBD server against a client written here, over a real Unix domain socket, with a disk in memory: the
// negotiation, the commands, refused requests, requests in flight together, failures of the disk and of the client.
using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using Weims.Core;
using Weims.Usb.Disk;
using static Weims.Usb.Disk.NbdServer;

/// <summary>A disk in memory, which can be slowed down, made to fail at an offset, or made to vanish.</summary>
sealed class MemoryStore(int sectors, int sectorSize = 512, bool readOnly = false) : IBlockStore
{
    public readonly byte[] Data = new byte[(long)sectors * sectorSize];
    public long Length => Data.Length;
    public int SectorSize => sectorSize;
    public bool ReadOnly => readOnly;
    public Func<long, int> Delay = _ => 0;
    public Func<long, Exception?> Fault = _ => null;
    public int Writes, Flushes, Active, MostActive, Cancelled;

    async ValueTask Enter(long offset, CancellationToken token)
    {
        int now = Interlocked.Increment(ref Active);
        lock (Data) MostActive = Math.Max(MostActive, now);
        try { if (Delay(offset) is > 0 and var ms) await Task.Delay(ms, token); }
        catch (OperationCanceledException) { Interlocked.Increment(ref Cancelled); Interlocked.Decrement(ref Active); throw; }
        if (Fault(offset) is { } e) { Interlocked.Decrement(ref Active); throw e; }
    }

    public async ValueTask Read(long offset, Memory<byte> buffer, CancellationToken token)
    {
        await Enter(offset, token);
        lock (Data) Data.AsSpan((int)offset, buffer.Length).CopyTo(buffer.Span);
        Interlocked.Decrement(ref Active);
    }

    public async ValueTask Write(long offset, ReadOnlyMemory<byte> buffer, CancellationToken token)
    {
        await Enter(offset, token);
        lock (Data) buffer.Span.CopyTo(Data.AsSpan((int)offset));
        Interlocked.Increment(ref Writes);
        Interlocked.Decrement(ref Active);
    }

    public ValueTask Flush(CancellationToken token) { Interlocked.Increment(ref Flushes); return ValueTask.CompletedTask; }
    public void Dispose() { }
}

/// <summary>Just enough of an NBD client to drive the server through every path.</summary>
sealed class NbdTestClient : IAsyncDisposable
{
    readonly Socket socket;
    public readonly NetworkStream Stream;
    NbdTestClient(Socket s) { socket = s; Stream = new NetworkStream(s, ownsSocket: true); }

    public static async Task<NbdTestClient> Connect(string path)
    {
        var s = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await s.ConnectAsync(new UnixDomainSocketEndPoint(path));
        return new NbdTestClient(s);
    }

    public async Task<(ulong Magic, ulong Opt, ushort Flags)> Hello()
    {
        var b = await Read(18);
        return (BinaryPrimitives.ReadUInt64BigEndian(b), BinaryPrimitives.ReadUInt64BigEndian(b.AsSpan(8)), BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(16)));
    }

    public async Task<byte[]> Read(int n) { var b = new byte[n]; await Stream.ReadExactlyAsync(b).AsTask().WaitAsync(TimeSpan.FromSeconds(10)); return b; }
    public Task Send(byte[] b) => Stream.WriteAsync(b).AsTask();
    public Task Flags(uint flags) { var b = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, flags); return Send(b); }

    public Task Option(uint option, byte[] data, ulong magic = IHaveOpt)
    {
        var b = new byte[16 + data.Length];
        BinaryPrimitives.WriteUInt64BigEndian(b, magic);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(8), option);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(12), (uint)data.Length);
        data.CopyTo(b, 16);
        return Send(b);
    }

    public async Task<(ulong Magic, uint Option, uint Type, byte[] Data)> OptionReply()
    {
        var h = await Read(20);
        var data = await Read((int)BinaryPrimitives.ReadUInt32BigEndian(h.AsSpan(16)));
        return (BinaryPrimitives.ReadUInt64BigEndian(h), BinaryPrimitives.ReadUInt32BigEndian(h.AsSpan(8)), BinaryPrimitives.ReadUInt32BigEndian(h.AsSpan(12)), data);
    }

    public static byte[] InfoRequest(string name, params ushort[] requests)
    {
        var n = Encoding.UTF8.GetBytes(name);
        var b = new byte[6 + n.Length + 2 * requests.Length];
        BinaryPrimitives.WriteUInt32BigEndian(b, (uint)n.Length);
        n.CopyTo(b, 4);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(4 + n.Length), (ushort)requests.Length);
        for (int i = 0; i < requests.Length; i++) BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(6 + n.Length + 2 * i), requests[i]);
        return b;
    }

    /// <summary>The information replies up to the ACK, or the error reply type.</summary>
    public async Task<(uint Final, ulong Size, ushort Flags, uint Min, uint Preferred, uint Max)> Info(uint option, string name)
    {
        await Option(option, InfoRequest(name, InfoBlockSize));
        ulong size = 0; ushort flags = 0; uint min = 0, pref = 0, max = 0;
        while (true)
        {
            var r = await OptionReply();
            if (r.Type != RepInfo) return (r.Type, size, flags, min, pref, max);
            switch (BinaryPrimitives.ReadUInt16BigEndian(r.Data))
            {
                case InfoExport: size = BinaryPrimitives.ReadUInt64BigEndian(r.Data.AsSpan(2)); flags = BinaryPrimitives.ReadUInt16BigEndian(r.Data.AsSpan(10)); break;
                case InfoBlockSize: min = BinaryPrimitives.ReadUInt32BigEndian(r.Data.AsSpan(2)); pref = BinaryPrimitives.ReadUInt32BigEndian(r.Data.AsSpan(6)); max = BinaryPrimitives.ReadUInt32BigEndian(r.Data.AsSpan(10)); break;
            }
        }
    }

    /// <summary>Hello, flags, NBD_OPT_GO: into transmission.</summary>
    public async Task Go()
    {
        await Hello();
        await Flags(FlagFixedNewstyle | FlagNoZeroes);
        if ((await Info(OptGo, "")).Final != RepAck) throw new IOException("NBD_OPT_GO was refused");
    }

    public Task Request(ushort type, ulong handle, ulong offset, uint length, ReadOnlyMemory<byte> data = default, ushort flags = 0)
    {
        var b = new byte[28 + data.Length];
        BinaryPrimitives.WriteUInt32BigEndian(b, RequestMagic);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(4), flags);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(6), type);
        BinaryPrimitives.WriteUInt64BigEndian(b.AsSpan(8), handle);
        BinaryPrimitives.WriteUInt64BigEndian(b.AsSpan(16), offset);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(24), length);
        data.Span.CopyTo(b.AsSpan(28));
        return Send(b);
    }

    public async Task<(uint Magic, uint Error, ulong Handle)> Reply()
    {
        var h = await Read(16);
        return (BinaryPrimitives.ReadUInt32BigEndian(h), BinaryPrimitives.ReadUInt32BigEndian(h.AsSpan(4)), BinaryPrimitives.ReadUInt64BigEndian(h.AsSpan(8)));
    }

    /// <summary>Whether the server has closed the connection: a read returns nothing or fails within the time.</summary>
    public async Task<bool> Closed(int milliseconds = 3000)
    {
        try { return await Stream.ReadAsync(new byte[1]).AsTask().WaitAsync(TimeSpan.FromMilliseconds(milliseconds)) == 0; }
        catch (TimeoutException) { return false; }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException) { return true; }
    }

    public ValueTask DisposeAsync() { socket.Dispose(); return ValueTask.CompletedTask; }
}

static class NbdTests
{
    /// <summary>A server on a fresh socket; the listener closes and the socket file goes when the serving ends.</summary>
    public static (string Path, Task<NbdEnd> Served, CancellationTokenSource Stop) Start(IBlockStore store, List<string>? log = null)
    {
        string path = QmpEndpoint.PathFor("weims-nbd-test-" + Guid.NewGuid().ToString("N"));
        QmpEndpoint.Prepare(path, path);
        var listener = NbdServer.Listen(path);
        var stop = new CancellationTokenSource();
        var server = new NbdServer(store, m => { if (log != null) lock (log) log.Add(m); });
        var served = Task.Run(async () =>
        {
            try { return await server.Serve(listener, stop.Token); }
            finally { listener.Dispose(); try { File.Delete(path); } catch (IOException) { } }
        });
        return (path, served, stop);
    }

    static async Task<bool> Ends(Task<NbdEnd> served, NbdEnd expected, int seconds = 5)
    {
        try { return await served.WaitAsync(TimeSpan.FromSeconds(seconds)) == expected; } catch (TimeoutException) { return false; }
    }

    static byte[] Pattern(int length, int seed) { var b = new byte[length]; new Random(seed).NextBytes(b); return b; }

    public static async Task Run(Action<bool, string> Check)
    {
        // ---- N1: negotiation ----
        {
            var store = new MemoryStore(2048);
            Pattern(store.Data.Length, 1).CopyTo(store.Data, 0);
            var (path, served, stop) = Start(store);
            await using var c = await NbdTestClient.Connect(path);
            var hello = await c.Hello();
            Check(hello.Magic == NbdMagic && hello.Opt == IHaveOpt && hello.Flags == (FlagFixedNewstyle | FlagNoZeroes), "N1 the server greets in fixed newstyle with no zeroes offered");
            await c.Flags(FlagFixedNewstyle | FlagNoZeroes);
            await c.Option(99, [1, 2, 3]);
            var unknown = await c.OptionReply();
            Check(unknown.Magic == OptReplyMagic && unknown.Option == 99 && unknown.Type == RepErrUnsup, "N1 an unknown option is answered 'unsupported'");
            await c.Option(8, []); // NBD_OPT_STRUCTURED_REPLY, which QEMU asks for first
            Check((await c.OptionReply()).Type == RepErrUnsup, "N1 structured replies are declined, so the client uses simple ones");
            await c.Option(OptList, []);
            var listed = await c.OptionReply();
            var ack = await c.OptionReply();
            Check(listed.Type == RepServer && Encoding.UTF8.GetString(listed.Data, 4, listed.Data.Length - 4) == DefaultExport && ack.Type == RepAck, "N1 NBD_OPT_LIST names the one export, then ACK");
            await c.Option(OptList, [0]);
            Check((await c.OptionReply()).Type == RepErrInvalid, "N1 NBD_OPT_LIST with data is invalid");
            var info = await c.Info(OptInfo, DefaultExport);
            Check(info.Final == RepAck && info.Size == (ulong)store.Length, "N1 NBD_OPT_INFO by name: export information, then ACK, and the connection stays in negotiation");
            Check((await c.Info(OptInfo, "other")).Final == RepErrUnknown, "N1 NBD_OPT_INFO for a name the server does not have: unknown");
            await c.Option(OptGo, [0, 0, 0]);
            Check((await c.OptionReply()).Type == RepErrInvalid, "N1 a malformed NBD_OPT_GO is invalid, and negotiation goes on");
            Check((await c.Info(OptGo, "")).Final == RepAck, "N1 NBD_OPT_GO for the default export enters transmission");
            await c.Request(CmdRead, 7, 512, 512);
            var r = await c.Reply();
            Check(r.Magic == SimpleReplyMagic && r.Error == 0 && r.Handle == 7 && (await c.Read(512)).AsSpan().SequenceEqual(store.Data.AsSpan(512, 512)), "N1 after NBD_OPT_GO a read is served");
            await c.Request(CmdDisc, 8, 0, 0);
            Check(await Ends(served, NbdEnd.Disconnected), "N1 NBD_CMD_DISC ends the connection");
        }
        {
            var store = new MemoryStore(64);
            var (path, served, _) = Start(store);
            await using var c = await NbdTestClient.Connect(path);
            await c.Hello();
            await c.Flags(FlagFixedNewstyle); // no NO_ZEROES: the old reply carries 124 zeroes
            await c.Option(OptExportName, Encoding.UTF8.GetBytes(DefaultExport));
            var answer = await c.Read(134);
            Check(BinaryPrimitives.ReadUInt64BigEndian(answer) == (ulong)store.Length && answer.AsSpan(10).IndexOfAnyExcept((byte)0) < 0, "N1 NBD_OPT_EXPORT_NAME: size, flags and 124 zeroes");
            await c.Request(CmdRead, 1, 0, 512);
            Check((await c.Reply()).Error == 0 && (await c.Read(512)).Length == 512, "N1 after NBD_OPT_EXPORT_NAME a read is served");
            await c.DisposeAsync();
            Check(await Ends(served, NbdEnd.Closed), "N1 a client that closes without a goodbye ends the connection as closed");
        }
        {
            var (path, served, _) = Start(new MemoryStore(64));
            await using var c = await NbdTestClient.Connect(path);
            await c.Hello(); await c.Flags(FlagFixedNewstyle | FlagNoZeroes);
            await c.Option(OptExportName, Encoding.UTF8.GetBytes("other"));
            Check(await c.Closed() && await Ends(served, NbdEnd.Aborted), "N1 NBD_OPT_EXPORT_NAME for a name the server does not have closes the connection");
        }
        {
            var (path, served, _) = Start(new MemoryStore(64));
            await using var c = await NbdTestClient.Connect(path);
            await c.Hello(); await c.Flags(FlagFixedNewstyle | FlagNoZeroes);
            await c.Option(OptAbort, []);
            Check((await c.OptionReply()).Type == RepAck && await c.Closed() && await Ends(served, NbdEnd.Aborted), "N1 NBD_OPT_ABORT is acknowledged and ends the connection");
        }
        {
            var (path, served, _) = Start(new MemoryStore(64));
            await using var c = await NbdTestClient.Connect(path);
            await c.Hello(); await c.Flags(FlagFixedNewstyle | FlagNoZeroes);
            await c.Option(OptGo, NbdTestClient.InfoRequest(""), magic: 0x1122334455667788);
            Check(await c.Closed() && await Ends(served, NbdEnd.ProtocolError), "N1 an option without the right magic closes the connection");
        }
        {
            var (path, served, _) = Start(new MemoryStore(64));
            await using var c = await NbdTestClient.Connect(path);
            await c.Hello(); await c.Flags(0);
            Check(await c.Closed() && await Ends(served, NbdEnd.ProtocolError), "N1 a client that does not speak fixed newstyle is closed");
        }
        {
            var (path, served, _) = Start(new MemoryStore(64));
            await using var c = await NbdTestClient.Connect(path);
            await c.Go();
            await c.Request(CmdRead, 1, 0, 512);
            var b = await c.Reply(); await c.Read(512);
            var bad = new byte[28]; BinaryPrimitives.WriteUInt32BigEndian(bad, 0xdeadbeef);
            await c.Send(bad);
            Check(b.Error == 0 && await c.Closed() && await Ends(served, NbdEnd.ProtocolError), "N1 a request without the request magic closes the connection");
        }

        // ---- N2: what the client is told matches the disk ----
        foreach (var (sector, ro) in new[] { (512, false), (4096, true), (4096, false) })
        {
            var store = new MemoryStore(256, sector, ro);
            var (path, _, stop) = Start(store);
            await using var c = await NbdTestClient.Connect(path);
            await c.Hello(); await c.Flags(FlagFixedNewstyle | FlagNoZeroes);
            var info = await c.Info(OptGo, DefaultExport);
            ushort expected = (ushort)(TxHasFlags | TxSendFlush | (ro ? TxReadOnly : TxSendFua));
            Check(info.Final == RepAck && info.Size == (ulong)store.Length && info.Flags == expected && info.Min == sector && info.Preferred == Math.Max(4096, sector) && info.Max == MaxRequest,
                $"N2 {sector}-byte sectors{(ro ? ", read-only" : "")}: size {info.Size}, flags {info.Flags:x}, block sizes {info.Min}/{info.Preferred}/{info.Max}");
            stop.Cancel();
        }

        // ---- N3: reads, writes and flushes go both ways ----
        {
            var store = new MemoryStore(8192);
            var (path, served, _) = Start(store);
            await using var c = await NbdTestClient.Connect(path);
            await c.Go();
            var data = Pattern(1 << 20, 3);
            await c.Request(CmdWrite, 11, 1 << 20, (uint)data.Length, data);
            var w = await c.Reply();
            Check(w.Error == 0 && w.Handle == 11 && store.Data.AsSpan(1 << 20, data.Length).SequenceEqual(data), "N3 a 1 MiB write lands on the disk");
            await c.Request(CmdRead, 12, 1 << 20, (uint)data.Length);
            var r = await c.Reply();
            Check(r.Error == 0 && r.Handle == 12 && (await c.Read(data.Length)).AsSpan().SequenceEqual(data), "N3 reading it back gives the same bytes");
            await c.Request(CmdFlush, 13, 0, 0);
            Check((await c.Reply()) is { Error: 0, Handle: 13 } && store.Flushes == 1, "N3 a flush reaches the disk");
            await c.Request(CmdWrite, 14, 0, 512, Pattern(512, 4), CmdFlagFua);
            Check((await c.Reply()).Error == 0 && store.Flushes == 2, "N3 a write with FUA is flushed before it is answered");
            await c.Request(CmdDisc, 15, 0, 0);
            Check(await Ends(served, NbdEnd.Disconnected), "N3 goodbye");
        }

        // ---- N4: refused requests, one by one, on a connection that stays ----
        {
            var store = new MemoryStore(2048);
            Pattern(store.Data.Length, 5).CopyTo(store.Data, 0);
            var before = store.Data.ToArray();
            var (path, served, _) = Start(store);
            await using var c = await NbdTestClient.Connect(path);
            await c.Go();
            ulong end = (ulong)store.Length;
            var cases = new (string Name, ushort Type, ulong Offset, uint Length, bool Payload)[]
            {
                ("a read past the end", CmdRead, end - 512, 1024, false),
                ("a read at the end", CmdRead, end, 512, false),
                ("a read far past the end", CmdRead, ulong.MaxValue - 511, 512, false),
                ("a read of length 0", CmdRead, 0, 0, false),
                ("a read at an offset that is not a sector's", CmdRead, 100, 512, false),
                ("a read whose length is not whole sectors", CmdRead, 0, 100, false),
                ("a read over the largest request", CmdRead, 0, MaxRequest + 512, false),
                ("a write past the end", CmdWrite, end - 512, 1024, true),
                ("a write whose length is not whole sectors", CmdWrite, 0, 700, true),
                ("a write over the largest request", CmdWrite, 0, MaxRequest + 512, true),
                ("trim, which was not offered", 4, 0, 512, false),
                ("write zeroes, which was not offered", 6, 0, 512, false),
                ("an unknown command", 42, 0, 0, false),
            };
            ulong handle = 100;
            foreach (var (name, type, offset, length, payload) in cases)
            {
                await c.Request(type, ++handle, offset, length, payload ? new byte[length] : default);
                var r = await c.Reply();
                Check(r.Magic == SimpleReplyMagic && r.Error == EINVAL && r.Handle == handle, $"N4 {name}: EINVAL");
            }
            await c.Request(CmdRead, 999, 0, 512);
            Check((await c.Reply()) is { Error: 0, Handle: 999 } && (await c.Read(512)).AsSpan().SequenceEqual(before.AsSpan(0, 512)), "N4 the connection still serves after every refusal");
            Check(store.Writes == 0 && store.Data.AsSpan().SequenceEqual(before), "N4 nothing refused reached the disk");
            await c.Request(CmdDisc, 1000, 0, 0);
            await Ends(served, NbdEnd.Disconnected);
        }

        // ---- N5: a read-only disk ----
        {
            var store = new MemoryStore(64, readOnly: true);
            Pattern(store.Data.Length, 6).CopyTo(store.Data, 0);
            var before = store.Data.ToArray();
            var (path, served, _) = Start(store);
            await using var c = await NbdTestClient.Connect(path);
            await c.Go();
            await c.Request(CmdWrite, 1, 0, 4096, new byte[4096]);
            Check((await c.Reply()).Error == EPERM, "N5 a write to a read-only export is answered EPERM");
            await c.Request(CmdRead, 2, 0, 4096);
            Check((await c.Reply()).Error == 0 && (await c.Read(4096)).AsSpan().SequenceEqual(before.AsSpan(0, 4096)) && store.Writes == 0 && store.Data.AsSpan().SequenceEqual(before),
                "N5 the disk was not written, and reads go on");
            await c.Request(CmdDisc, 3, 0, 0);
            await Ends(served, NbdEnd.Disconnected);
        }

        // ---- N6: sixteen requests in flight, finishing in the opposite order ----
        {
            var store = new MemoryStore(16 * 128);
            Pattern(store.Data.Length, 7).CopyTo(store.Data, 0);
            // Request i asks for the i-th 64 KiB and takes (16 - i) * 15 ms: the last one sent finishes first.
            store.Delay = offset => (16 - (int)(offset / 65536)) * 15;
            var (path, served, _) = Start(store);
            await using var c = await NbdTestClient.Connect(path);
            await c.Go();
            for (int i = 0; i < 16; i++) await c.Request(CmdRead, 0xabc0000000000000UL + (ulong)i, (ulong)i * 65536, 65536);
            var order = new List<int>();
            bool match = true;
            for (int i = 0; i < 16; i++)
            {
                var r = await c.Reply();
                int index = (int)(r.Handle - 0xabc0000000000000UL);
                var data = await c.Read(65536);
                order.Add(index);
                match &= r.Error == 0 && index is >= 0 and < 16 && data.AsSpan().SequenceEqual(store.Data.AsSpan(index * 65536, 65536));
            }
            Check(match && order.Distinct().Count() == 16, "N6 every one of 16 replies carries its request's handle and its data");
            Check(!order.SequenceEqual(Enumerable.Range(0, 16)) && store.MostActive >= 8, $"N6 the requests ran together and were answered as they finished (order {string.Join(',', order)}, at most {store.MostActive} at once)");
            await c.Request(CmdDisc, 1, 0, 0);
            await Ends(served, NbdEnd.Disconnected);
        }

        // ---- N7: the disk fails ----
        {
            var store = new MemoryStore(64);
            store.Fault = offset => offset == 4096 ? new IOException("a bad sector") : offset == 8192 ? new DiskGoneException("unplugged") : null;
            var log = new List<string>();
            var (path, served, _) = Start(store, log);
            await using var c = await NbdTestClient.Connect(path);
            await c.Go();
            await c.Request(CmdRead, 1, 4096, 512);
            Check((await c.Reply()) is { Error: EIO, Handle: 1 }, "N7 a read the disk fails is answered EIO");
            await c.Request(CmdWrite, 2, 4096, 512, new byte[512]);
            Check((await c.Reply()) is { Error: EIO, Handle: 2 }, "N7 a write the disk fails is answered EIO");
            await c.Request(CmdRead, 3, 0, 512);
            Check((await c.Reply()).Error == 0 && (await c.Read(512)).Length == 512, "N7 after an I/O error the connection goes on");
            await c.Request(CmdRead, 4, 8192, 512);
            Check((await c.Reply()) is { Error: EIO, Handle: 4 }, "N7 a read on a disk that has gone is answered EIO");
            Check(await c.Closed() && await Ends(served, NbdEnd.DiskGone), "N7 a disk that has gone ends the connection, as DiskGone");
        }

        // ---- N8: the client goes away with requests in flight ----
        {
            var store = new MemoryStore(64);
            store.Delay = _ => 2000;
            var (path, served, _) = Start(store);
            var c = await NbdTestClient.Connect(path);
            await c.Go();
            for (int i = 0; i < 8; i++) await c.Request(CmdRead, (ulong)i, (ulong)i * 512, 512);
            await Task.Delay(200);
            int inFlight = store.Active;
            await c.DisposeAsync();
            var t = System.Diagnostics.Stopwatch.StartNew();
            Check(await Ends(served, NbdEnd.Closed) && t.ElapsedMilliseconds < 1500, $"N8 a client gone with {inFlight} requests in flight ends the serving at once ({t.ElapsedMilliseconds} ms), without waiting for them");
            Check(store.Active == 0 && store.Cancelled == inFlight, $"N8 the requests in flight were stopped, none is left running ({store.Cancelled} cancelled)");
        }

        // ---- N9: one client only; goodbye ends the server ----
        {
            var store = new MemoryStore(64);
            var log = new List<string>();
            var (path, served, _) = Start(store, log);
            await using var first = await NbdTestClient.Connect(path);
            await first.Go();
            await using var second = await NbdTestClient.Connect(path);
            Check(await second.Closed(), "N9 a second connection is closed at once");
            await first.Request(CmdRead, 1, 0, 512);
            Check((await first.Reply()).Error == 0 && (await first.Read(512)).Length == 512, "N9 the first connection goes on serving");
            // A write sent just before the goodbye is still finished and answered.
            store.Delay = _ => 300;
            await first.Request(CmdWrite, 2, 512, 512, Pattern(512, 9));
            await first.Request(CmdDisc, 3, 0, 0);
            var w = await first.Reply();
            Check(w is { Error: 0, Handle: 2 } && store.Data.AsSpan(512, 512).SequenceEqual(Pattern(512, 9)), "N9 a request in flight at the goodbye is finished and answered");
            Check(await first.Closed() && await Ends(served, NbdEnd.Disconnected), "N9 after the goodbye the server ends");
            await using var late = await TryConnect(path);
            Check(late == null, "N9 after the server ended nobody can connect");
            lock (log) Check(log.Contains("a second connection was refused"), "N9 the refused connection is logged");
        }
    }

    static async Task<NbdTestClient?> TryConnect(string path)
    {
        try { return await NbdTestClient.Connect(path); } catch (SocketException) { return null; }
    }
}
