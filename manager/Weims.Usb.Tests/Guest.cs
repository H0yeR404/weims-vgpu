// SPDX-License-Identifier: GPL-2.0-or-later
// The other end of the connection, standing in for QEMU's usb-redir device: it asks what a guest would ask.
using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Threading.Channels;
using Weims.Usb.Redir;

sealed class Guest : IAsyncDisposable
{
    /// <summary>
    /// What QEMU's device says it has: every capability of the protocol (hw/usb/redirect.c, usbredir_create_parser,
    /// with streams on, and the disconnect acknowledgement libusbredirparser adds for a guest end). The run against
    /// a real QEMU checks its hello against this.
    /// </summary>
    public const RedirCaps Qemu = RedirCaps.BulkStreams | RedirCaps.ConnectDeviceVersion | RedirCaps.Filter | RedirCaps.DeviceDisconnectAck
        | RedirCaps.EpInfoMaxPacketSize | RedirCaps.Ids64 | RedirCaps.BulkLength32 | RedirCaps.BulkReceiving;
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    readonly ConcurrentDictionary<ulong, TaskCompletionSource<RedirPacket>> waiting = new();
    readonly Channel<RedirPacket> events = Channel.CreateUnbounded<RedirPacket>();
    readonly Task reader;
    long next = 0x1000;
    public RedirLink Link { get; }
    /// <summary>Every packet that arrived, in order.</summary>
    public ConcurrentQueue<RedirPacket> Log { get; } = new();

    Guest(RedirLink link) { Link = link; reader = Task.Run(Read); }

    public static async Task<Guest> Open(Stream stream, RedirCaps caps = Qemu) => new(await RedirLink.Open(stream, "qemu usb-redir guest test", default, caps));

    async Task Read()
    {
        try
        {
            while (await Link.Read(default) is { } p)
            {
                Log.Enqueue(p);
                if (!waiting.TryRemove(p.Id, out var asked) || !asked.TrySetResult(p)) events.Writer.TryWrite(p);
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or EndOfStreamException) { }
        events.Writer.TryComplete();
    }

    /// <summary>The next packet of this type that answers no request; packets of other types before it are skipped.</summary>
    public async Task<RedirPacket> Event(RedirType type)
    {
        using var limit = new CancellationTokenSource(Patience);
        while (true)
        {
            var p = await events.Reader.ReadAsync(limit.Token);
            if (p.Type == type) return p;
        }
    }

    /// <summary>Whether a packet of this type that answers no request arrives within the time.</summary>
    public async Task<bool> Quiet(RedirType type, int milliseconds)
    {
        using var limit = new CancellationTokenSource(milliseconds);
        try { while (true) if ((await events.Reader.ReadAsync(limit.Token)).Type == type) return false; }
        catch (OperationCanceledException) { return true; }
        catch (ChannelClosedException) { return true; }
    }

    /// <summary>Sends a request under a new id; the task is its answer.</summary>
    public (ulong Id, Task<RedirPacket> Answer) Begin(RedirType type, byte[] header, byte[]? data = null)
    {
        ulong id = (ulong)Interlocked.Increment(ref next);
        var asked = new TaskCompletionSource<RedirPacket>(TaskCreationOptions.RunContinuationsAsynchronously);
        waiting[id] = asked;
        Link.Send(type, id, header, data);
        return (id, asked.Task.WaitAsync(Patience));
    }
    public Task<RedirPacket> Ask(RedirType type, byte[] header, byte[]? data = null) => Begin(type, header, data).Answer;
    public void Tell(RedirType type, ulong id = 0, byte[]? header = null) => Link.Send(type, id, header ?? []);

    public static byte[] ControlHeader(byte requestType, byte request, int value, int index, int length)
    {
        var h = new byte[10];
        h[0] = (byte)(requestType & 0x80); h[1] = request; h[2] = requestType;
        Wire.U16(h, 4, value); Wire.U16(h, 6, index); Wire.U16(h, 8, length);
        return h;
    }
    /// <summary>The bulk header as this connection's capabilities lay it out: without 32-bit lengths it has no high half.</summary>
    public byte[] BulkHeader(byte endpoint, int length)
    {
        var h = new byte[Wire.TypeHeaderLength(RedirType.BulkPacket, Link.Ours, Link.Peer)];
        h[0] = endpoint; Wire.U16(h, 2, length & 0xffff);
        if (h.Length >= 10) Wire.U16(h, 8, length >> 16);
        return h;
    }
    public static int BulkLength(RedirPacket p) => Wire.U16(p.Header, 2) | (p.Header.Length >= 10 ? Wire.U16(p.Header, 8) << 16 : 0);

    public async Task<(UsbStatus Status, byte[] Data)> Control(byte requestType, byte request, int value, int index, int length, byte[]? data = null)
    {
        var p = await Ask(RedirType.ControlPacket, ControlHeader(requestType, request, value, index, length), data);
        return ((UsbStatus)p.Header[3], p.Data);
    }
    public (ulong Id, Task<RedirPacket> Answer) BeginIn(byte endpoint, int length) => Begin(RedirType.BulkPacket, BulkHeader(endpoint, length));
    public async Task<(UsbStatus Status, byte[] Data)> BulkIn(byte endpoint, int length)
    {
        var p = await BeginIn(endpoint, length).Answer;
        return ((UsbStatus)p.Header[1], p.Data);
    }
    public async Task<(UsbStatus Status, int Length)> BulkOut(byte endpoint, byte[] data)
    {
        var p = await Ask(RedirType.BulkPacket, BulkHeader(endpoint, data.Length), data);
        return ((UsbStatus)p.Header[1], BulkLength(p));
    }
    public async Task<(UsbStatus Status, byte Value)> SetConfiguration(byte value)
    {
        var p = await Ask(RedirType.SetConfiguration, [value]);
        return ((UsbStatus)p.Header[0], p.Header[1]);
    }

    public async ValueTask DisposeAsync() { await Link.DisposeAsync(); await Task.WhenAny(reader, Task.Delay(1000)); }

    /// <summary>Two ends of a connection in memory.</summary>
    public static (Stream A, Stream B) Pair()
    {
        Pipe ab = new(), ba = new();
        return (new Duplex(ba.Reader.AsStream(), ab.Writer.AsStream()), new Duplex(ab.Reader.AsStream(), ba.Writer.AsStream()));
    }

    sealed class Duplex(Stream input, Stream output) : Stream
    {
        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => input.Read(buffer, offset, count);
        public override void Write(byte[] buffer, int offset, int count) => output.Write(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) => input.ReadAsync(buffer, token);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default) => output.WriteAsync(buffer, token);
        public override void Flush() => output.Flush();
        public override Task FlushAsync(CancellationToken token) => output.FlushAsync(token);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) { output.Dispose(); input.Dispose(); } base.Dispose(disposing); }
    }
}
