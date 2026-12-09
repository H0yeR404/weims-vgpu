// SPDX-License-Identifier: GPL-2.0-or-later
// Simulated USB devices: what the usbredir host is tested against, with no hardware and no driver.
using System.Buffers.Binary;
using System.Text;
using Weims.Usb.Devices;
using Weims.Usb.Redir;

/// <summary>
/// An IN endpoint of a simulated device: the device queues what it has to send, the host's reads take it in
/// order. One queued unit is one USB transfer: a read ends where the unit ends, as at a short packet, and what
/// a smaller read leaves of a unit goes to the next read.
/// </summary>
sealed class InPipe
{
    readonly object gate = new();
    readonly Queue<byte[]?> units = new();
    readonly LinkedList<(Memory<byte> Room, TaskCompletionSource<UsbResult> Done)> readers = new();
    byte[]? rest;
    int restAt;
    bool gone;
    public bool Halted { get; private set; }
    public int Waiting { get { lock (gate) return readers.Count; } }

    public void Send(byte[] unit) { lock (gate) { units.Enqueue(unit); Serve(); } }
    /// <summary>The endpoint halts when the reads reach this point of the queue.</summary>
    public void Stall() { lock (gate) { units.Enqueue(null); Serve(); } }
    /// <summary>The endpoint halts now.</summary>
    public void Halt() { lock (gate) { Halted = true; Serve(); } }
    public void ClearHalt() { lock (gate) { Halted = false; Serve(); } }
    public void Reset() { lock (gate) { units.Clear(); rest = null; Halted = false; } }
    public void Unplug() { lock (gate) { gone = true; Serve(); } }

    public Task<UsbResult> Read(Memory<byte> room, CancellationToken token)
    {
        var done = new TaskCompletionSource<UsbResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        LinkedListNode<(Memory<byte>, TaskCompletionSource<UsbResult>)> node;
        lock (gate) { node = readers.AddLast((room, done)); Serve(); }
        if (!done.Task.IsCompleted)
            token.Register(() => { lock (gate) { if (node.List != null) readers.Remove(node); } done.TrySetResult(UsbStatus.Cancelled); });
        return done.Task;
    }

    void Serve()
    {
        while (readers.Count > 0)
        {
            var (room, done) = readers.First!.Value;
            if (gone) { readers.RemoveFirst(); done.TrySetResult(UsbStatus.IoError); continue; }
            if (Halted) { readers.RemoveFirst(); done.TrySetResult(UsbStatus.Stall); continue; }
            if (rest == null)
            {
                if (units.Count == 0) return;
                if (units.Dequeue() is not { } unit) { Halted = true; continue; }
                rest = unit; restAt = 0;
            }
            int count = Math.Min(room.Length, rest.Length - restAt);
            rest.AsSpan(restAt, count).CopyTo(room.Span);
            restAt += count;
            if (restAt == rest.Length) rest = null;
            readers.RemoveFirst();
            done.TrySetResult(new UsbResult(UsbStatus.Success, count));
        }
    }
}

abstract class SimDevice : IUsbDevice
{
    readonly TaskCompletionSource gone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    protected byte Configuration;
    public int Resets, ConfigurationsSet;
    public UsbSpeed Speed { get; init; } = UsbSpeed.High;
    public abstract ReadOnlyMemory<byte> DeviceDescriptor { get; }
    protected abstract byte[] ConfigurationDescriptor { get; }
    public ReadOnlyMemory<byte> ActiveConfiguration => Configuration == 0 ? default : ConfigurationDescriptor;
    public Task Gone => gone.Task;
    public virtual void Unplug() => gone.TrySetResult();

    public virtual Task<UsbStatus> SetConfiguration(byte value, CancellationToken token)
    {
        ConfigurationsSet++;
        if (value != 0 && value != ConfigurationDescriptor[5]) return Task.FromResult(UsbStatus.Stall);
        Configuration = value;
        return Task.FromResult(UsbStatus.Success);
    }
    public virtual Task<UsbStatus> SetInterface(byte number, byte alternate, CancellationToken token) => Task.FromResult(alternate == 0 ? UsbStatus.Success : UsbStatus.Stall);
    public virtual Task<UsbStatus> Reset(CancellationToken token) { Resets++; return Task.FromResult(UsbStatus.Success); }
    public abstract Task<UsbStatus> ClearHalt(byte endpoint, CancellationToken token);
    public abstract Task<UsbResult> Transfer(byte endpoint, Memory<byte> data, CancellationToken token);

    protected virtual byte[]? ClassRequest(UsbSetup setup, Memory<byte> data) => null;
    protected virtual string[] Strings => ["Weims", "Simulated device", "WEIMS0000001"];

    public virtual Task<UsbResult> Control(UsbSetup setup, Memory<byte> data, CancellationToken token)
    {
        byte[]? answer = (setup.RequestType, setup.Request) switch
        {
            (0x80, 6) => (setup.Value >> 8) switch
            {
                1 => DeviceDescriptor.ToArray(),
                2 => ConfigurationDescriptor,
                3 when (setup.Value & 0xff) == 0 => [4, 3, 0x09, 0x04],
                3 when (setup.Value & 0xff) <= Strings.Length => Text(Strings[(setup.Value & 0xff) - 1]),
                _ => null
            },
            (0x80, 0) or (0x81, 0) or (0x82, 0) => [0, 0],
            _ => ClassRequest(setup, data)
        };
        if (answer == null) return Task.FromResult<UsbResult>(UsbStatus.Stall);
        if (!setup.In) return Task.FromResult(new UsbResult(UsbStatus.Success, data.Length));
        int count = Math.Min(Math.Min(answer.Length, setup.Length), data.Length);
        answer.AsSpan(0, count).CopyTo(data.Span);
        return Task.FromResult(new UsbResult(UsbStatus.Success, count));
    }

    static byte[] Text(string s)
    {
        var bytes = new byte[2 + 2 * s.Length];
        bytes[0] = (byte)bytes.Length; bytes[1] = 3;
        Encoding.Unicode.GetBytes(s, bytes.AsSpan(2));
        return bytes;
    }

    public ValueTask DisposeAsync() { Unplug(); return ValueTask.CompletedTask; }
}

/// <summary>
/// A USB stick: mass storage, SCSI commands, bulk-only transport, over an image in a stream. A command that
/// fails with data still owed to the host halts the bulk-in endpoint, as sticks do, so that the host has to
/// clear the halt before it reads the status.
/// </summary>
sealed class SimDisk(Stream image, bool readOnly = false) : SimDevice
{
    public const int Block = 512;
    const byte In = 0x81, Out = 0x02;
    static readonly byte[] Device = [18, 1, 0x00, 0x02, 0, 0, 0, 64, 0x09, 0x12, 0x01, 0x00, 0x00, 0x01, 1, 2, 3, 1];
    static readonly byte[] Config =
    [
        9, 2, 32, 0, 1, 1, 0, 0x80, 250,
        9, 4, 0, 0, 2, 8, 6, 0x50, 0,
        7, 5, In, 2, 0x00, 0x02, 0,
        7, 5, Out, 2, 0x00, 0x02, 0
    ];
    readonly object gate = new();
    readonly InPipe input = new();
    readonly long blocks = image.Length / Block;
    bool haltedOut;
    (byte Key, byte Code, byte Qualifier) sense;
    // The command whose data the host is still sending.
    (uint Tag, uint Length, long Lba, byte[] Data, int At)? writing;

    /// <summary>The operation codes of the commands that arrived, in order.</summary>
    public List<byte> Commands { get; } = [];
    public InPipe Input => input;
    public override ReadOnlyMemory<byte> DeviceDescriptor => Device;
    protected override byte[] ConfigurationDescriptor => Config;
    protected override string[] Strings => ["Weims", "Test Disk", "WEIMS0000001"];

    public override void Unplug() { input.Unplug(); base.Unplug(); }
    public override Task<UsbStatus> Reset(CancellationToken token) { lock (gate) { writing = null; haltedOut = false; input.Reset(); } return base.Reset(token); }
    public override Task<UsbStatus> SetConfiguration(byte value, CancellationToken token) { lock (gate) { writing = null; haltedOut = false; input.Reset(); } return base.SetConfiguration(value, token); }

    protected override byte[]? ClassRequest(UsbSetup setup, Memory<byte> data)
    {
        if (setup is { RequestType: 0xa1, Request: 0xfe }) return [0];
        if (setup is { RequestType: 0x21, Request: 0xff }) { lock (gate) { writing = null; } return []; }
        return null;
    }

    public override Task<UsbStatus> ClearHalt(byte endpoint, CancellationToken token)
    {
        if (endpoint == In) input.ClearHalt(); else lock (gate) haltedOut = false;
        return Task.FromResult(UsbStatus.Success);
    }

    public override Task<UsbResult> Transfer(byte endpoint, Memory<byte> data, CancellationToken token)
    {
        if (Gone.IsCompleted) return Task.FromResult<UsbResult>(UsbStatus.IoError);
        if (endpoint == In) return input.Read(data, token);
        if (endpoint != Out) return Task.FromResult<UsbResult>(UsbStatus.Invalid);
        lock (gate)
        {
            if (haltedOut) return Task.FromResult<UsbResult>(UsbStatus.Stall);
            if (writing is { } w)
            {
                int count = Math.Min(data.Length, w.Data.Length - w.At);
                data.Span[..count].CopyTo(w.Data.AsSpan(w.At));
                writing = w = w with { At = w.At + count };
                if (w.At == w.Data.Length)
                {
                    writing = null;
                    bool ok = !readOnly;
                    if (ok) { image.Position = w.Lba * Block; image.Write(w.Data); } else sense = (7, 0x27, 0);
                    Status(w.Tag, w.Length - (uint)w.Data.Length, ok);
                }
            }
            else if (data.Length != 31 || BinaryPrimitives.ReadUInt32LittleEndian(data.Span) != 0x43425355)
            {
                // Not a command: both endpoints halt until the host resets the transport.
                haltedOut = true; input.Halt();
                return Task.FromResult<UsbResult>(UsbStatus.Stall);
            }
            else Command(data.Span);
            return Task.FromResult(new UsbResult(UsbStatus.Success, data.Length));
        }
    }

    void Status(uint tag, uint residue, bool ok)
    {
        var csw = new byte[13];
        BinaryPrimitives.WriteUInt32LittleEndian(csw, 0x53425355);
        BinaryPrimitives.WriteUInt32LittleEndian(csw.AsSpan(4), tag);
        BinaryPrimitives.WriteUInt32LittleEndian(csw.AsSpan(8), residue);
        csw[12] = (byte)(ok ? 0 : 1);
        input.Send(csw);
    }

    void Command(ReadOnlySpan<byte> cbw)
    {
        uint tag = BinaryPrimitives.ReadUInt32LittleEndian(cbw[4..]), length = BinaryPrimitives.ReadUInt32LittleEndian(cbw[8..]);
        bool toHost = (cbw[12] & 0x80) != 0;
        var cdb = cbw.Slice(15, 16);
        Commands.Add(cdb[0]);
        byte[]? answer = null;
        long lba = 0; uint count = 0;
        bool ok = true;
        switch (cdb[0])
        {
            case 0x00 or 0x1b or 0x1e or 0x2f: break;
            case 0x35: image.Flush(); break;
            case 0x03:
                answer = new byte[18];
                answer[0] = 0x70; answer[2] = sense.Key; answer[7] = 10; answer[12] = sense.Code; answer[13] = sense.Qualifier;
                sense = default;
                break;
            case 0x12 when (cdb[1] & 1) == 0:
                answer = new byte[36];
                answer[1] = 0x80; answer[2] = 4; answer[3] = 2; answer[4] = 31;
                Encoding.ASCII.GetBytes("Weims   Test Disk       1.0 ", answer.AsSpan(8));
                break;
            case 0x12 when cdb[2] == 0x00: answer = [0, 0, 0, 2, 0x00, 0x80]; break;
            case 0x12 when cdb[2] == 0x80: answer = [0, 0x80, 0, 12, .. "WEIMS0000001"u8]; break;
            case 0x1a: answer = [3, 0, (byte)(readOnly ? 0x80 : 0), 0]; break;
            case 0x5a: answer = [0, 6, 0, (byte)(readOnly ? 0x80 : 0), 0, 0, 0, 0]; break;
            case 0x23:
                answer = new byte[12];
                answer[3] = 8; BinaryPrimitives.WriteUInt32BigEndian(answer.AsSpan(4), (uint)blocks); answer[8] = 2; answer[10] = 2;
                break;
            case 0x25:
                answer = new byte[8];
                BinaryPrimitives.WriteUInt32BigEndian(answer, (uint)Math.Min(blocks - 1, uint.MaxValue)); BinaryPrimitives.WriteUInt32BigEndian(answer.AsSpan(4), Block);
                break;
            case 0x9e when (cdb[1] & 0x1f) == 0x10:
                answer = new byte[32];
                BinaryPrimitives.WriteUInt64BigEndian(answer, (ulong)(blocks - 1)); BinaryPrimitives.WriteUInt32BigEndian(answer.AsSpan(8), Block);
                break;
            case 0xa0: answer = new byte[16]; answer[3] = 8; break;
            case 0x28 or 0x2a: lba = BinaryPrimitives.ReadUInt32BigEndian(cdb[2..]); count = BinaryPrimitives.ReadUInt16BigEndian(cdb[7..]); break;
            case 0x88 or 0x8a: lba = (long)BinaryPrimitives.ReadUInt64BigEndian(cdb[2..]); count = BinaryPrimitives.ReadUInt32BigEndian(cdb[10..]); break;
            default: ok = false; sense = (5, cdb[0] == 0x12 ? (byte)0x24 : (byte)0x20, 0); break;
        }
        bool reading = cdb[0] is 0x28 or 0x88, writes = cdb[0] is 0x2a or 0x8a;
        if (reading || writes)
        {
            if (lba < 0 || lba + count > blocks || count > (64 << 20) / Block) { ok = false; sense = (5, 0x21, 0); }
            else if (reading) { answer = new byte[count * Block]; image.Position = lba * Block; image.ReadExactly(answer); }
            else if (count > 0)
            {
                // The data comes next; the status follows it.
                if (!toHost && length >= count * Block) { writing = (tag, length, lba, new byte[count * Block], 0); return; }
                ok = false; sense = (5, 0x24, 0);
            }
        }
        if (!ok || answer == null || !toHost)
        {
            // Nothing to send where the host waits for data: the bulk-in endpoint halts, and the status is read after the halt is cleared.
            if (toHost && length > 0) input.Stall();
            Status(tag, length, ok);
            return;
        }
        if (answer.Length > length) answer = answer[..(int)length];
        if (length > 0) input.Send(answer);
        Status(tag, length - (uint)answer.Length, true);
    }
}

/// <summary>
/// A device with an interrupt endpoint in each direction, and a second interface whose first setting has no
/// endpoints and whose second has two bulk ones, as a network function's data interface has.
/// </summary>
sealed class SimPanel : SimDevice
{
    public const byte ReportIn = 0x81, ReportOut = 0x01, DataIn = 0x82, DataOut = 0x02;
    static readonly byte[] Device = [18, 1, 0x00, 0x02, 0, 0, 0, 64, 0x09, 0x12, 0x02, 0x00, 0x34, 0x12, 1, 2, 3, 1];
    static readonly byte[] Config =
    [
        9, 2, 64, 0, 2, 7, 0, 0x80, 50,
        9, 4, 0, 0, 2, 3, 0, 0, 0,
        7, 5, ReportIn, 3, 8, 0, 10,
        7, 5, ReportOut, 3, 8, 0, 10,
        9, 4, 1, 0, 0, 0x0a, 0, 0, 0,
        9, 4, 1, 1, 2, 0x0a, 0, 0, 0,
        7, 5, DataIn, 2, 0x00, 0x02, 0,
        7, 5, DataOut, 2, 0x00, 0x02, 0
    ];
    public InPipe Reports { get; } = new();
    public InPipe Data { get; } = new();
    public List<byte[]> Written { get; } = [];
    public List<(byte Number, byte Alternate)> Settings { get; } = [];
    /// <summary>A control request that is never answered, for the time limit.</summary>
    public bool Deaf;
    public override ReadOnlyMemory<byte> DeviceDescriptor => Device;
    protected override byte[] ConfigurationDescriptor => Config;

    public override void Unplug() { Reports.Unplug(); Data.Unplug(); base.Unplug(); }
    public override Task<UsbStatus> SetInterface(byte number, byte alternate, CancellationToken token)
    {
        if (number > 1 || alternate > number) return Task.FromResult(UsbStatus.Stall);
        Settings.Add((number, alternate));
        return Task.FromResult(UsbStatus.Success);
    }
    public override Task<UsbStatus> ClearHalt(byte endpoint, CancellationToken token)
    {
        (endpoint == ReportIn ? Reports : Data).ClearHalt();
        return Task.FromResult(UsbStatus.Success);
    }
    public override Task<UsbResult> Control(UsbSetup setup, Memory<byte> data, CancellationToken token)
    {
        if (!Deaf) return base.Control(setup, data, token);
        var never = new TaskCompletionSource<UsbResult>();
        token.Register(() => never.TrySetCanceled(token));
        return never.Task;
    }
    public override Task<UsbResult> Transfer(byte endpoint, Memory<byte> data, CancellationToken token)
    {
        if (Gone.IsCompleted) return Task.FromResult<UsbResult>(UsbStatus.IoError);
        if (endpoint == ReportIn) return Reports.Read(data, token);
        if (endpoint == DataIn) return Data.Read(data, token);
        lock (Written) Written.Add(data.ToArray());
        return Task.FromResult(new UsbResult(UsbStatus.Success, data.Length));
    }
}
