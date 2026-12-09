// SPDX-License-Identifier: GPL-2.0-or-later
using System.Buffers.Binary;
using System.Threading.Channels;

namespace Weims.Usb.Redir;

/// <summary>
/// One usbredir connection: the hello exchange, packets in, packets out. Packets are written by one task in
/// the order they were sent, so a caller on any thread never interleaves with another.
/// </summary>
public sealed class RedirLink : IAsyncDisposable
{
    /// <summary>
    /// What this end has. QEMU's device needs the endpoint sizes, 64-bit ids and 32-bit bulk lengths on an
    /// xHCI controller and rejects a peer without them. Not offered: bulk streams, buffered bulk input and the
    /// disconnect acknowledgement, which QEMU's device does not send.
    /// </summary>
    public const RedirCaps Capabilities = RedirCaps.ConnectDeviceVersion | RedirCaps.Filter | RedirCaps.EpInfoMaxPacketSize | RedirCaps.Ids64 | RedirCaps.BulkLength32;

    readonly Stream stream;
    readonly RedirCaps ours;
    readonly Channel<byte[]> outbound = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });
    readonly Task writer;
    bool peerKnown;
    int pending;

    public RedirCaps Peer { get; private set; }
    public RedirCaps Ours => ours;
    public string PeerVersion { get; private set; } = "";
    /// <summary>Packets sent and not yet written: a receiving stream drops its packets while the peer does not read.</summary>
    public int Pending => Volatile.Read(ref pending);

    RedirLink(Stream stream, RedirCaps ours) { this.stream = stream; this.ours = ours; writer = Task.Run(Write); }

    /// <summary>
    /// Sends this end's hello and waits for the peer's. Nothing else may be sent before the peer's hello is in:
    /// until then neither end knows the other's capabilities, which set the length of every later header.
    /// </summary>
    public static async Task<RedirLink> Open(Stream stream, string version, CancellationToken token, RedirCaps capabilities = Capabilities)
    {
        var link = new RedirLink(stream, capabilities);
        try
        {
            var (header, data) = Wire.Hello(version, capabilities);
            link.Queue(Wire.Frame(RedirType.Hello, 0, header, data, 12));
            var hello = await link.Read(token) ?? throw new EndOfStreamException("The usbredir peer closed before its hello.");
            if (hello.Type != RedirType.Hello) throw new InvalidDataException($"The usbredir peer began with packet type {(uint)hello.Type}, not a hello.");
            return link;
        }
        catch { await link.DisposeAsync(); throw; }
    }

    /// <summary>The next packet, or null where the peer closed the connection between two packets.</summary>
    public async ValueTask<RedirPacket?> Read(CancellationToken token)
    {
        int headerLength = peerKnown ? Wire.HeaderLength(ours, Peer) : 12;
        var head = new byte[headerLength];
        int got = await stream.ReadAtLeastAsync(head, headerLength, false, token);
        if (got == 0) return null;
        if (got < headerLength) throw new EndOfStreamException("The usbredir peer closed inside a packet header.");
        var type = (RedirType)BinaryPrimitives.ReadUInt32LittleEndian(head);
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4));
        ulong id = headerLength == 16 ? BinaryPrimitives.ReadUInt64LittleEndian(head.AsSpan(8)) : BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(8));
        int typeLength = Wire.TypeHeaderLength(type, ours, Peer);
        if (typeLength < 0 || length < typeLength || length > Wire.MaxPacket)
            throw new InvalidDataException($"usbredir packet type {(uint)type} with length {length} is not valid.");
        var header = new byte[typeLength];
        var data = new byte[length - typeLength];
        await stream.ReadExactlyAsync(header, token);
        await stream.ReadExactlyAsync(data, token);
        if (type == RedirType.Hello && !peerKnown)
        {
            int end = Array.IndexOf(header, (byte)0);
            PeerVersion = System.Text.Encoding.ASCII.GetString(header, 0, end < 0 ? header.Length : end);
            Peer = data.Length >= 4 ? (RedirCaps)BinaryPrimitives.ReadUInt32LittleEndian(data) : RedirCaps.None;
            peerKnown = true;
        }
        return new(type, id, header, data);
    }

    /// <summary>Queues one packet. The type's header must have the length the two ends' capabilities give it.</summary>
    public void Send(RedirType type, ulong id, ReadOnlySpan<byte> header, ReadOnlySpan<byte> data = default)
    {
        if (!peerKnown) throw new InvalidOperationException("No usbredir packet may be sent before the peer's hello.");
        if (header.Length != Wire.TypeHeaderLength(type, ours, Peer)) throw new ArgumentException($"usbredir packet type {type} has a header of another length.", nameof(header));
        Queue(Wire.Frame(type, id, header, data, Wire.HeaderLength(ours, Peer)));
    }

    void Queue(byte[] frame)
    {
        Interlocked.Increment(ref pending);
        // A closed link drops what is sent to it; its reader is who notices the end.
        if (!outbound.Writer.TryWrite(frame)) Interlocked.Decrement(ref pending);
    }

    async Task Write()
    {
        try
        {
            while (await outbound.Reader.WaitToReadAsync())
            {
                while (outbound.Reader.TryRead(out var frame))
                {
                    await stream.WriteAsync(frame);
                    Interlocked.Decrement(ref pending);
                }
                await stream.FlushAsync();
            }
        }
        // The connection is gone, whatever the stream calls it: what is sent from here on is dropped, and the reader ends the session.
        catch (Exception) { outbound.Writer.TryComplete(); }
    }

    public async ValueTask DisposeAsync()
    {
        outbound.Writer.TryComplete();
        // What is queued is written first, for a second at most: a peer that stopped reading must not hold this up.
        await Task.WhenAny(writer, Task.Delay(1000));
        await stream.DisposeAsync();
    }
}
