// SPDX-License-Identifier: GPL-2.0-or-later
using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;

namespace Weims.Usb.Disk;

/// <summary>How a served connection ended.</summary>
public enum NbdEnd
{
    /// <summary>The client said goodbye (NBD_CMD_DISC): QEMU let go of the disk.</summary>
    Disconnected,
    /// <summary>The client went away without a goodbye (QEMU ended).</summary>
    Closed,
    /// <summary>The client gave up during the negotiation (NBD_OPT_ABORT, or a name this server does not have).</summary>
    Aborted,
    /// <summary>The client sent something that is not NBD.</summary>
    ProtocolError,
    /// <summary>The disk behind the store went away.</summary>
    DiskGone,
    /// <summary>The server was told to stop.</summary>
    Cancelled,
}

/// <summary>
/// A Network Block Device server for one disk and one client, QEMU's nbd block driver. It speaks the fixed newstyle
/// negotiation (NBD_OPT_GO, NBD_OPT_INFO, NBD_OPT_EXPORT_NAME, NBD_OPT_LIST, NBD_OPT_ABORT; every other option is
/// answered "unsupported", so QEMU falls back to simple replies) and the commands READ, WRITE (with FUA), FLUSH and
/// DISC. Requests run side by side, as many as QEMU sends (it keeps at most 16 in flight); replies go out one at a
/// time in the order the requests finish. Requests that are not whole sectors, or lie outside the disk, are refused
/// one by one without dropping the connection.
/// Reference: https://github.com/NetworkBlockDevice/nbd/blob/master/doc/proto.md
/// </summary>
public sealed class NbdServer(IBlockStore store, Action<string> log, string export = NbdServer.DefaultExport)
{
    public const string DefaultExport = "disk";
    /// <summary>The largest request served: QEMU's block layer splits larger ones.</summary>
    public const int MaxRequest = 32 << 20;
    const int MaxInFlight = 16, BudgetMiB = 64;

    public const ulong NbdMagic = 0x4e42444d41474943, IHaveOpt = 0x49484156454f5054, OptReplyMagic = 0x0003e889045565a9;
    public const uint RequestMagic = 0x25609513, SimpleReplyMagic = 0x67446698;
    public const ushort FlagFixedNewstyle = 1, FlagNoZeroes = 2;
    public const uint OptExportName = 1, OptAbort = 2, OptList = 3, OptInfo = 6, OptGo = 7;
    public const uint RepAck = 1, RepServer = 2, RepInfo = 3, RepErrUnsup = 0x80000001, RepErrInvalid = 0x80000003, RepErrUnknown = 0x80000006, RepErrTooBig = 0x80000009;
    public const ushort InfoExport = 0, InfoBlockSize = 3;
    public const ushort TxHasFlags = 1, TxReadOnly = 2, TxSendFlush = 4, TxSendFua = 8;
    public const ushort CmdRead = 0, CmdWrite = 1, CmdDisc = 2, CmdFlush = 3, CmdFlagFua = 1;
    public const uint EPERM = 1, EIO = 5, EINVAL = 22;

    long reads, writes, flushes, readBytes, writtenBytes, errors;

    /// <summary>The transmission flags QEMU is told: read-only or not, and that flush and FUA are understood.</summary>
    public ushort TransmissionFlags => (ushort)(TxHasFlags | TxSendFlush | (store.ReadOnly ? TxReadOnly : TxSendFua));

    /// <summary>Makes a listening Unix domain socket at the path; a file already there is an error, not replaced.</summary>
    public static Socket Listen(string path)
    {
        var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try { listener.Bind(new UnixDomainSocketEndPoint(path)); listener.Listen(4); return listener; }
        catch { listener.Dispose(); throw; }
    }

    /// <summary>
    /// Serves the first client that connects until it goes; every later connection is closed at once, so the disk
    /// has one writer. Returns how the first connection ended. The listener stays open: its owner closes it.
    /// </summary>
    public async Task<NbdEnd> Serve(Socket listener, CancellationToken token)
    {
        Socket first;
        try { first = await listener.AcceptAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return NbdEnd.Cancelled; }
        log("a client connected");
        using var served = CancellationTokenSource.CreateLinkedTokenSource(token);
        var refusing = RefuseOthers(listener, served.Token);
        try { return await ServeConnection(new NetworkStream(first, ownsSocket: true), token).ConfigureAwait(false); }
        finally { served.Cancel(); await refusing.ConfigureAwait(false); }
    }

    async Task RefuseOthers(Socket listener, CancellationToken token)
    {
        while (true)
        {
            Socket other;
            try { other = await listener.AcceptAsync(token).ConfigureAwait(false); }
            catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException) { return; }
            log("a second connection was refused");
            other.Dispose();
        }
    }

    /// <summary>Negotiates and serves one connection until it ends; the stream is closed on return.</summary>
    public async Task<NbdEnd> ServeConnection(Stream stream, CancellationToken token)
    {
        await using var _ = stream;
        NbdEnd end;
        try
        {
            if (await Negotiate(stream, token).ConfigureAwait(false) is { } refused) end = refused;
            else end = await Transmit(stream, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { end = NbdEnd.Cancelled; }
        catch (Exception e) when (e is EndOfStreamException or IOException or ObjectDisposedException or SocketException) { log("negotiation: " + e.Message); end = NbdEnd.Closed; }
        log($"connection ended ({end}): {reads} reads ({readBytes >> 20} MiB), {writes} writes ({writtenBytes >> 20} MiB), {flushes} flushes, {errors} errors");
        return end;
    }

    // ---- negotiation ----

    bool Names(string name) => name.Length == 0 || name == export;

    /// <summary>Runs the option haggling; null once the client has entered transmission, else how the connection ends.</summary>
    async Task<NbdEnd?> Negotiate(Stream s, CancellationToken token)
    {
        var hello = new byte[18];
        BinaryPrimitives.WriteUInt64BigEndian(hello, NbdMagic);
        BinaryPrimitives.WriteUInt64BigEndian(hello.AsSpan(8), IHaveOpt);
        BinaryPrimitives.WriteUInt16BigEndian(hello.AsSpan(16), FlagFixedNewstyle | FlagNoZeroes);
        await s.WriteAsync(hello, token).ConfigureAwait(false);
        var four = new byte[4];
        await s.ReadExactlyAsync(four, token).ConfigureAwait(false);
        uint clientFlags = BinaryPrimitives.ReadUInt32BigEndian(four);
        if ((clientFlags & FlagFixedNewstyle) == 0 || (clientFlags & ~(uint)(FlagFixedNewstyle | FlagNoZeroes)) != 0)
        { log($"client flags {clientFlags:x} refused"); return NbdEnd.ProtocolError; }
        bool noZeroes = (clientFlags & FlagNoZeroes) != 0;
        var head = new byte[16];
        while (true)
        {
            await s.ReadExactlyAsync(head, token).ConfigureAwait(false);
            if (BinaryPrimitives.ReadUInt64BigEndian(head) != IHaveOpt) { log("an option without the option magic"); return NbdEnd.ProtocolError; }
            uint option = BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(8)), length = BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(12));
            if (length > 4096)
            {
                await Discard(s, length, token).ConfigureAwait(false);
                if (option == OptExportName) return NbdEnd.Aborted;
                await OptionReply(s, option, RepErrTooBig, [], token).ConfigureAwait(false);
                continue;
            }
            var data = new byte[length];
            await s.ReadExactlyAsync(data, token).ConfigureAwait(false);
            switch (option)
            {
                case OptExportName:
                {
                    // The old way in: no reply on failure but the connection closing, and no block size information.
                    if (!Names(Encoding.UTF8.GetString(data))) { log("NBD_OPT_EXPORT_NAME for an export this server does not have"); return NbdEnd.Aborted; }
                    var info = new byte[10 + (noZeroes ? 0 : 124)];
                    BinaryPrimitives.WriteUInt64BigEndian(info, (ulong)store.Length);
                    BinaryPrimitives.WriteUInt16BigEndian(info.AsSpan(8), TransmissionFlags);
                    await s.WriteAsync(info, token).ConfigureAwait(false);
                    return null;
                }
                case OptAbort:
                    try { await OptionReply(s, option, RepAck, [], token).ConfigureAwait(false); } catch (IOException) { } // the client may close first
                    return NbdEnd.Aborted;
                case OptList:
                    if (length != 0) { await OptionReply(s, option, RepErrInvalid, [], token).ConfigureAwait(false); break; }
                    var name = Encoding.UTF8.GetBytes(export);
                    var entry = new byte[4 + name.Length];
                    BinaryPrimitives.WriteUInt32BigEndian(entry, (uint)name.Length);
                    name.CopyTo(entry, 4);
                    await OptionReply(s, option, RepServer, entry, token).ConfigureAwait(false);
                    await OptionReply(s, option, RepAck, [], token).ConfigureAwait(false);
                    break;
                case OptInfo or OptGo:
                {
                    if (!ParseInfoRequest(data, out var requested)) { await OptionReply(s, option, RepErrInvalid, [], token).ConfigureAwait(false); break; }
                    if (!Names(requested)) { await OptionReply(s, option, RepErrUnknown, [], token).ConfigureAwait(false); break; }
                    var exportInfo = new byte[12];
                    BinaryPrimitives.WriteUInt16BigEndian(exportInfo, InfoExport);
                    BinaryPrimitives.WriteUInt64BigEndian(exportInfo.AsSpan(2), (ulong)store.Length);
                    BinaryPrimitives.WriteUInt16BigEndian(exportInfo.AsSpan(10), TransmissionFlags);
                    await OptionReply(s, option, RepInfo, exportInfo, token).ConfigureAwait(false);
                    // Sent whether asked for or not: requests that are not whole sectors are refused either way.
                    var blocks = new byte[14];
                    BinaryPrimitives.WriteUInt16BigEndian(blocks, InfoBlockSize);
                    BinaryPrimitives.WriteUInt32BigEndian(blocks.AsSpan(2), (uint)store.SectorSize);
                    BinaryPrimitives.WriteUInt32BigEndian(blocks.AsSpan(6), (uint)Math.Max(4096, store.SectorSize));
                    BinaryPrimitives.WriteUInt32BigEndian(blocks.AsSpan(10), MaxRequest);
                    await OptionReply(s, option, RepInfo, blocks, token).ConfigureAwait(false);
                    await OptionReply(s, option, RepAck, [], token).ConfigureAwait(false);
                    if (option == OptGo) return null;
                    break;
                }
                default:
                    await OptionReply(s, option, RepErrUnsup, [], token).ConfigureAwait(false);
                    break;
            }
        }
    }

    /// <summary>NBD_OPT_INFO and NBD_OPT_GO carry: name length, name, count of information requests, the requests.</summary>
    static bool ParseInfoRequest(byte[] data, out string name)
    {
        name = "";
        if (data.Length < 6) return false;
        uint nameLength = BinaryPrimitives.ReadUInt32BigEndian(data);
        if (nameLength > (uint)data.Length - 6) return false;
        int count = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(4 + (int)nameLength));
        if (data.Length != 6 + (int)nameLength + 2 * count) return false;
        name = Encoding.UTF8.GetString(data, 4, (int)nameLength);
        return true;
    }

    static async Task OptionReply(Stream s, uint option, uint type, byte[] data, CancellationToken token)
    {
        var reply = new byte[20 + data.Length];
        BinaryPrimitives.WriteUInt64BigEndian(reply, OptReplyMagic);
        BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(8), option);
        BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(12), type);
        BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(16), (uint)data.Length);
        data.CopyTo(reply, 20);
        await s.WriteAsync(reply, token).ConfigureAwait(false);
    }

    static async Task Discard(Stream s, long length, CancellationToken token)
    {
        var sink = new byte[Math.Min(length, 1 << 16)];
        while (length > 0)
        {
            int n = (int)Math.Min(length, sink.Length);
            await s.ReadExactlyAsync(sink.AsMemory(0, n), token).ConfigureAwait(false);
            length -= n;
        }
    }

    // ---- transmission ----

    /// <summary>Why a request is refused before it reaches the store, or 0.</summary>
    uint Check(ushort type, ulong offset, uint length)
    {
        switch (type)
        {
            case CmdRead or CmdWrite:
                if (length == 0 || length > MaxRequest) return EINVAL;
                if (offset % (ulong)store.SectorSize != 0 || length % (uint)store.SectorSize != 0) return EINVAL;
                if (offset > (ulong)store.Length || length > (ulong)store.Length - offset) return EINVAL;
                if (type == CmdWrite && store.ReadOnly) return EPERM;
                return 0;
            case CmdFlush:
                return 0;
            default:
                // Commands this server did not offer (trim, write zeroes, cache, block status) and unknown ones.
                return EINVAL;
        }
    }

    async Task<NbdEnd> Transmit(Stream s, CancellationToken token)
    {
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(token);
        var send = new SemaphoreSlim(1, 1);
        var slots = new SemaphoreSlim(MaxInFlight, MaxInFlight);
        // Memory in flight, in MiB: a request takes its share before its buffer is made. One request never needs more than the whole.
        var budget = new SemaphoreSlim(BudgetMiB, BudgetMiB);
        var running = new HashSet<Task>();
        bool gone = false;

        async Task Reply(ulong handle, uint error, ReadOnlyMemory<byte> data)
        {
            var header = new byte[16];
            BinaryPrimitives.WriteUInt32BigEndian(header, SimpleReplyMagic);
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), error);
            BinaryPrimitives.WriteUInt64BigEndian(header.AsSpan(8), handle);
            if (error != 0) Interlocked.Increment(ref errors);
            // Not cancelled half way: a reply cut short would leave the stream out of step. Closing the stream ends a stuck write.
            await send.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            try
            {
                await s.WriteAsync(header, CancellationToken.None).ConfigureAwait(false);
                if (!data.IsEmpty) await s.WriteAsync(data, CancellationToken.None).ConfigureAwait(false);
            }
            finally { send.Release(); }
        }

        async Task Execute(ushort type, ushort flags, ulong handle, long offset, AlignedBuffer? buffer, int units)
        {
            try
            {
                uint error = 0;
                try
                {
                    switch (type)
                    {
                        case CmdRead:
                            await store.Read(offset, buffer!.Memory, stopping.Token).ConfigureAwait(false);
                            Interlocked.Increment(ref reads); Interlocked.Add(ref readBytes, buffer.Memory.Length);
                            break;
                        case CmdWrite:
                            await store.Write(offset, buffer!.Memory, stopping.Token).ConfigureAwait(false);
                            if ((flags & CmdFlagFua) != 0) await store.Flush(stopping.Token).ConfigureAwait(false);
                            Interlocked.Increment(ref writes); Interlocked.Add(ref writtenBytes, buffer.Memory.Length);
                            break;
                        case CmdFlush:
                            await store.Flush(stopping.Token).ConfigureAwait(false);
                            Interlocked.Increment(ref flushes);
                            break;
                    }
                }
                catch (DiskGoneException e) { error = EIO; gone = true; log("the disk has gone: " + e.Message); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { error = EIO; log($"{(type == CmdRead ? "read" : type == CmdWrite ? "write" : "flush")} at {offset}: {e.Message}"); }
                await Reply(handle, error, type == CmdRead && error == 0 ? buffer!.Memory : default).ConfigureAwait(false);
            }
            catch (Exception e) when (e is OperationCanceledException or IOException or ObjectDisposedException or SocketException) { } // the connection is ending
            finally
            {
                buffer?.Dispose();
                if (units > 0) budget.Release(units);
                slots.Release();
                if (gone) try { stopping.Cancel(); } catch (ObjectDisposedException) { }
            }
        }

        NbdEnd end;
        var header = new byte[28];
        try
        {
            while (true)
            {
                try { await s.ReadExactlyAsync(header, stopping.Token).ConfigureAwait(false); }
                catch (EndOfStreamException) { end = NbdEnd.Closed; break; }
                if (BinaryPrimitives.ReadUInt32BigEndian(header) != RequestMagic) { log("a request without the request magic"); end = NbdEnd.ProtocolError; break; }
                ushort flags = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(4)), type = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(6));
                ulong handle = BinaryPrimitives.ReadUInt64BigEndian(header.AsSpan(8)), offset = BinaryPrimitives.ReadUInt64BigEndian(header.AsSpan(16));
                uint length = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(24));
                if (type == CmdDisc) { end = NbdEnd.Disconnected; break; }
                if (Check(type, offset, length) is var refused and not 0)
                {
                    if (type == CmdWrite) await Discard(s, length, stopping.Token).ConfigureAwait(false);
                    await Reply(handle, refused, default).ConfigureAwait(false);
                    continue;
                }
                await slots.WaitAsync(stopping.Token).ConfigureAwait(false);
                int units = 0;
                AlignedBuffer? buffer = null;
                try
                {
                    if (type is CmdRead or CmdWrite)
                    {
                        for (int need = (int)((length + (1u << 20) - 1) >> 20); units < need; units++) await budget.WaitAsync(stopping.Token).ConfigureAwait(false);
                        buffer = new AlignedBuffer((int)length);
                        if (type == CmdWrite) await s.ReadExactlyAsync(buffer.Memory, stopping.Token).ConfigureAwait(false);
                    }
                }
                catch
                {
                    buffer?.Dispose();
                    if (units > 0) budget.Release(units);
                    slots.Release();
                    throw;
                }
                var task = Task.Run(() => Execute(type, flags, handle, (long)offset, buffer, units), CancellationToken.None);
                lock (running) running.Add(task);
                _ = task.ContinueWith(t => { lock (running) running.Remove(t); }, TaskScheduler.Default);
            }
        }
        catch (OperationCanceledException) { end = gone ? NbdEnd.DiskGone : NbdEnd.Cancelled; }
        catch (Exception e) when (e is EndOfStreamException or IOException or ObjectDisposedException or SocketException) { end = gone ? NbdEnd.DiskGone : NbdEnd.Closed; }

        // After a goodbye the requests still running are finished and answered before the connection closes, as the
        // protocol asks; in every other case there is nobody to answer, so the stream closes first and they end.
        if (end != NbdEnd.Disconnected) { stopping.Cancel(); await s.DisposeAsync().ConfigureAwait(false); }
        Task[] left;
        lock (running) left = [.. running];
        try { await Task.WhenAll(left).WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None).ConfigureAwait(false); }
        catch (TimeoutException) { log($"{left.Length} request(s) did not finish"); }
        if (end == NbdEnd.Disconnected) stopping.Cancel();
        return gone ? NbdEnd.DiskGone : end;
    }
}
