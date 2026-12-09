// SPDX-License-Identifier: GPL-2.0-or-later
using Weims.Usb.Devices;

namespace Weims.Usb.Redir;

/// <summary>
/// The host end of a usbredir connection: it presents one USB device to QEMU's <c>usb-redir</c> device and
/// carries out what the guest asks of it. It follows what the usbredir project's own host (usbredirhost.c) does,
/// with these differences: isochronous streams, bulk streams and buffered bulk input are not offered, and what a
/// guest's port reset does is the device's own decision (<see cref="IUsbDevice.Reset"/>).
///
/// A device can leave and another be attached on the same connection: QEMU's device stays in its guest port and
/// shows the guest an unplug and a plug. That is how a device that re-enumerates, as an iPhone does when macOS
/// switches its mode, is followed.
/// </summary>
public sealed class RedirHost(RedirLink link, Action<string>? log = null)
{
    /// <summary>USB allows a control transfer five seconds.</summary>
    public int ControlTimeoutMs { get; init; } = 5000;
    /// <summary>A receiving stream drops its packets while this many wait to be written, as usbredirhost does: the guest is not reading.</summary>
    const int StreamBacklog = 800;

    sealed class Pending(int index, Action<UsbResult> reply, CancellationTokenSource cancel, long order)
    {
        public readonly int Index = index;
        public readonly Action<UsbResult> Reply = reply;
        public readonly CancellationTokenSource Cancel = cancel;
        /// <summary>When the transfer was started, among all of them: the order its answer must keep on its endpoint.</summary>
        public readonly long Order = order;
        public bool Answered;
    }
    long started;

    /// <summary>
    /// The transfers in flight that <paramref name="which"/> picks, taken out and answered with <paramref name="status"/>
    /// in the order they were started. QEMU's usb-redir completes an answer the moment it arrives and asserts that
    /// it is the oldest packet on its endpoint (hw/usb/core.c, usb_packet_complete_one): one that overtakes an
    /// older one on the same endpoint ends QEMU. A dictionary's order is not the order of starting.
    /// </summary>
    List<Pending> AnswerInOrder(Func<Pending, bool> which, UsbStatus status)
    {
        var picked = transfers.Where(t => which(t.Value)).OrderBy(t => t.Value.Order).ToList();
        foreach (var (key, p) in picked) { transfers.Remove(key); p.Answered = true; p.Reply(status); }
        return [.. picked.Select(t => t.Value)];
    }

    sealed class Endpoint
    {
        public byte Type = Wire.TypeInvalid, Interval, Interface;
        public ushort MaxPacket;
        /// <summary>The last transfer started here: answers go to the guest in the order the transfers were started.</summary>
        public Task Tail = Task.CompletedTask;
        public CancellationTokenSource? Receiving;
    }

    readonly Action<string> log = log ?? (_ => { });
    readonly object gate = new();
    readonly Endpoint[] endpoints = [.. Enumerable.Range(0, Wire.Endpoints).Select(_ => new Endpoint())];
    readonly Dictionary<ulong, Pending> transfers = [];
    readonly Dictionary<byte, byte> alternates = [];
    IUsbDevice? device;
    UsbConfiguration? configuration;
    bool presented;
    ulong streamPacket;

    /// <summary>Whether the guest has been shown a device and not been told since that it left.</summary>
    public bool Presented { get { lock (gate) return presented; } }
    /// <summary>QEMU refused the device it was shown: its guest port cannot take a device of this speed, or a filter rule excludes it.</summary>
    public event Action? Rejected;

    /// <summary>Shows the guest this device. It leaves the guest when <see cref="IUsbDevice.Gone"/> completes or at <see cref="Detach"/>.</summary>
    public void Attach(IUsbDevice attached)
    {
        lock (gate)
        {
            if (device != null) throw new InvalidOperationException("A device is attached already.");
            device = attached;
            alternates.Clear();
            Load(attached);
            SendInfo();
            var d = attached.DeviceDescriptor.Span;
            Span<byte> connect = stackalloc byte[Wire.TypeHeaderLength(RedirType.DeviceConnect, link.Ours, link.Peer)];
            connect[0] = (byte)attached.Speed; connect[1] = d[4]; connect[2] = d[5]; connect[3] = d[6];
            d.Slice(8, 4).CopyTo(connect[4..]);
            if (connect.Length >= 10) d.Slice(12, 2).CopyTo(connect[8..]);
            link.Send(RedirType.DeviceConnect, 0, connect);
            presented = true;
        }
        _ = Watch(attached);
    }

    async Task Watch(IUsbDevice attached)
    {
        try { await attached.Gone.ConfigureAwait(false); } catch (Exception) { }
        Detach(attached);
    }

    /// <summary>Takes the device from the guest. What is in flight is answered as cancelled first, as QEMU's device expects of a host that lets go.</summary>
    public void Detach(IUsbDevice? only = null)
    {
        List<Pending> open;
        lock (gate)
        {
            if (device == null || (only != null && device != only)) return;
            open = Abandon(UsbStatus.Cancelled, false);
            device = null; configuration = null;
            if (presented) { presented = false; link.Send(RedirType.DeviceDisconnect, 0, default); }
        }
        foreach (var p in open) Abort(p);
    }

    /// <summary>Serves the guest until the connection closes.</summary>
    public async Task Run(CancellationToken token)
    {
        try
        {
            while (await link.Read(token).ConfigureAwait(false) is { } packet) await Handle(packet, token).ConfigureAwait(false);
        }
        finally { Detach(); }
    }

    async Task Handle(RedirPacket p, CancellationToken token)
    {
        switch (p.Type)
        {
            case RedirType.Reset: await Reset(token).ConfigureAwait(false); break;
            case RedirType.SetConfiguration: await SetConfiguration(p.Id, p.Header[0], token).ConfigureAwait(false); break;
            case RedirType.GetConfiguration: lock (gate) SendConfigurationStatus(p.Id, device != null ? UsbStatus.Success : UsbStatus.IoError); break;
            case RedirType.SetAltSetting: await SetAltSetting(p.Id, p.Header[0], p.Header[1], token).ConfigureAwait(false); break;
            case RedirType.GetAltSetting: GetAltSetting(p.Id, p.Header[0]); break;
            case RedirType.StartInterruptReceiving: StartReceiving(p.Id, p.Header[0]); break;
            case RedirType.StopInterruptReceiving: StopReceiving(p.Id, p.Header[0]); break;
            // No isochronous transfers yet: the guest's driver is told its stream failed.
            case RedirType.StartIsoStream: link.Send(RedirType.IsoStreamStatus, p.Id, [(byte)UsbStatus.IoError, p.Header[0]]); break;
            case RedirType.StopIsoStream: link.Send(RedirType.IsoStreamStatus, p.Id, [(byte)UsbStatus.Success, p.Header[0]]); break;
            case RedirType.CancelDataPacket: Cancel(p.Id); break;
            case RedirType.ControlPacket: Control(p); break;
            case RedirType.BulkPacket: Bulk(p); break;
            case RedirType.InterruptPacket: InterruptOut(p); break;
            case RedirType.FilterReject:
                lock (gate) presented = false;
                log("QEMU refused the device.");
                Rejected?.Invoke();
                break;
            // A second hello is ignored, as libusbredirparser does; a filter and an isochronous packet have no use here.
            case RedirType.Hello or RedirType.FilterFilter or RedirType.IsoPacket: break;
            default: log($"Ignored usbredir packet type {(uint)p.Type}."); break;
        }
    }

    // ---- What the device is, as the guest is told ----

    void Load(IUsbDevice from)
    {
        configuration = UsbConfiguration.Parse(from.ActiveConfiguration.Span);
        for (int i = 0; i < endpoints.Length; i++)
        {
            var e = endpoints[i];
            e.Type = (i & 0x0f) == 0 ? Wire.TypeControl : Wire.TypeInvalid;
            e.Interval = 0; e.Interface = 0; e.MaxPacket = 0;
        }
        if (configuration == null) return;
        foreach (var number in configuration.Interfaces) LoadInterface(from, number);
    }

    void LoadInterface(IUsbDevice from, byte number)
    {
        if (configuration?.Find(number, alternates.GetValueOrDefault(number)) is not { } setting) return;
        foreach (var ep in setting.Endpoints)
        {
            if ((ep.Address & 0x0f) == 0) continue;
            var e = endpoints[Wire.Index(ep.Address)];
            e.Type = ep.Type; e.Interface = number;
            // QEMU's device refuses a whole device for one interrupt or isochronous endpoint with interval 0.
            e.Interval = ep.Interval == 0 && ep.Type is Wire.TypeInterrupt or Wire.TypeIso ? (byte)1 : ep.Interval;
            int size = ep.MaxPacketSize & 0x7ff;
            // A high-speed isochronous endpoint carries up to three packets a microframe.
            if (from.Speed == UsbSpeed.High && ep.Type == Wire.TypeIso) size *= ((ep.MaxPacketSize >> 11) & 3) switch { 1 => 2, 2 => 3, _ => 1 };
            e.MaxPacket = (ushort)size;
        }
    }

    void SendInfo()
    {
        var info = new byte[4 + 4 * Wire.MaxInterfaces];
        var numbers = configuration?.Interfaces ?? [];
        int count = Math.Min(numbers.Count, Wire.MaxInterfaces);
        Wire.U32(info, 0, (uint)count);
        for (int i = 0; i < count; i++)
        {
            var setting = configuration!.Find(numbers[i], alternates.GetValueOrDefault(numbers[i])) ?? configuration.Find(numbers[i], 0);
            info[4 + i] = numbers[i];
            info[4 + 32 + i] = setting?.Class ?? 0; info[4 + 64 + i] = setting?.SubClass ?? 0; info[4 + 96 + i] = setting?.Protocol ?? 0;
        }
        link.Send(RedirType.InterfaceInfo, 0, info);
        var eps = new byte[Wire.TypeHeaderLength(RedirType.EpInfo, link.Ours, link.Peer)];
        for (int i = 0; i < Wire.Endpoints; i++)
        {
            eps[i] = endpoints[i].Type; eps[32 + i] = endpoints[i].Interval; eps[64 + i] = endpoints[i].Interface;
            if (eps.Length >= 160) Wire.U16(eps, 96 + 2 * i, endpoints[i].MaxPacket);
        }
        link.Send(RedirType.EpInfo, 0, eps);
    }

    void SendConfigurationStatus(ulong id, UsbStatus status) =>
        link.Send(RedirType.ConfigurationStatus, id, [(byte)status, configuration?.Value ?? 0]);

    // ---- Requests that change the device's state: the guest's next packet waits for them ----

    async Task Reset(CancellationToken token)
    {
        IUsbDevice? d;
        List<Pending> open;
        lock (gate)
        {
            if ((d = device) == null) return;
            // The guest's driver starts its streams again after a stall.
            open = Abandon(UsbStatus.Cancelled, true);
        }
        foreach (var p in open) Abort(p);
        if (await Try(() => d.Reset(token)).ConfigureAwait(false) != UsbStatus.Success)
        {
            log("The device did not come back from its reset.");
            Detach(d);
        }
    }

    async Task SetConfiguration(ulong id, byte value, CancellationToken token)
    {
        IUsbDevice? d;
        List<Pending> open;
        lock (gate)
        {
            if ((d = device) == null) { SendConfigurationStatus(id, UsbStatus.IoError); return; }
            open = Abandon(UsbStatus.Cancelled, false);
        }
        foreach (var p in open) Abort(p);
        // Asked of the device even where it is in this configuration already: by USB's rules the request also
        // returns every interface to its first setting and clears the endpoints' halts.
        var status = await Try(() => d.SetConfiguration(value, token)).ConfigureAwait(false);
        lock (gate)
        {
            if (device != d) { SendConfigurationStatus(id, UsbStatus.IoError); return; }
            alternates.Clear();
            Load(d);
            SendInfo();
            SendConfigurationStatus(id, status);
        }
    }

    async Task SetAltSetting(ulong id, byte number, byte alternate, CancellationToken token)
    {
        IUsbDevice? d;
        var open = new List<Pending>();
        lock (gate)
        {
            d = device;
            if (d == null || configuration?.Interfaces.Contains(number) != true)
            {
                link.Send(RedirType.AltSettingStatus, id, [(byte)(d == null ? UsbStatus.IoError : UsbStatus.Invalid), number, 0xff]);
                return;
            }
            bool Belongs(int i) => (i & 0x0f) != 0 && endpoints[i].Type != Wire.TypeInvalid && endpoints[i].Interface == number;
            for (int i = 0; i < endpoints.Length; i++)
                if (Belongs(i)) StopStream(endpoints[i], Wire.Address(i), false);
            open = AnswerInOrder(p => Belongs(p.Index), UsbStatus.Cancelled);
        }
        foreach (var p in open) Abort(p);
        var status = await Try(() => d.SetInterface(number, alternate, token)).ConfigureAwait(false);
        lock (gate)
        {
            if (device != d) { link.Send(RedirType.AltSettingStatus, id, [(byte)UsbStatus.IoError, number, 0xff]); return; }
            if (status == UsbStatus.Success)
            {
                // The new setting may have fewer endpoints than the old: forget the interface's, then read them again.
                for (int i = 0; i < endpoints.Length; i++)
                    if (endpoints[i].Interface == number && (i & 0x0f) != 0)
                    { endpoints[i].Type = Wire.TypeInvalid; endpoints[i].Interval = 0; endpoints[i].Interface = 0; endpoints[i].MaxPacket = 0; }
                alternates[number] = alternate;
                LoadInterface(d, number);
                SendInfo();
            }
            link.Send(RedirType.AltSettingStatus, id, [(byte)status, number, alternates.GetValueOrDefault(number)]);
        }
    }

    void GetAltSetting(ulong id, byte number)
    {
        lock (gate)
        {
            bool known = device != null && configuration?.Interfaces.Contains(number) == true;
            link.Send(RedirType.AltSettingStatus, id, [(byte)(known ? UsbStatus.Success : device == null ? UsbStatus.IoError : UsbStatus.Invalid), number, known ? alternates.GetValueOrDefault(number) : (byte)0xff]);
        }
    }

    async Task<UsbStatus> Try(Func<Task<UsbStatus>> request)
    {
        try { return await request().ConfigureAwait(false); }
        catch (OperationCanceledException) { return UsbStatus.Cancelled; }
        catch (Exception e) { log("The device failed a request: " + e.Message); return UsbStatus.IoError; }
    }

    // ---- Transfers ----

    void Control(RedirPacket p)
    {
        var h = p.Header;
        byte requestType = h[2], request = h[1];
        ushort value = Wire.U16(h, 4), index = Wire.U16(h, 6), length = Wire.U16(h, 8);
        bool incoming = (requestType & 0x80) != 0;
        var buffer = incoming ? new byte[length] : p.Data;
        void Reply(UsbResult r)
        {
            var o = (byte[])h.Clone();
            o[3] = (byte)r.Status; Wire.U16(o, 8, r.Length);
            link.Send(RedirType.ControlPacket, p.Id, o, incoming ? buffer.AsSpan(0, r.Length) : default);
        }
        IUsbDevice? d;
        lock (gate) d = device;
        if (d == null) { Reply(UsbStatus.IoError); return; }
        if (endpoints[Wire.Index(h[0])].Type != Wire.TypeControl || (!incoming && p.Data.Length != length)) { Reply(UsbStatus.Invalid); return; }
        // Clearing an endpoint's halt is done through the host's driver, which keeps its own record of the halt.
        if (requestType == 0x02 && request == 1 && value == 0 && length == 0)
            Start(Wire.Index(h[0]), p.Id, async token => await d.ClearHalt((byte)index, token).ConfigureAwait(false), Reply, ControlTimeoutMs, 0);
        else
            Start(Wire.Index(h[0]), p.Id, token => d.Control(new(requestType, request, value, index, length), buffer, token), Reply, ControlTimeoutMs, buffer.Length);
    }

    void Bulk(RedirPacket p)
    {
        var h = p.Header;
        byte ep = h[0];
        int length = Wire.U16(h, 2) | (h.Length >= 10 ? Wire.U16(h, 8) << 16 : 0);
        bool incoming = (ep & 0x80) != 0;
        byte[] buffer = [];
        void Reply(UsbResult r)
        {
            var o = (byte[])h.Clone();
            o[1] = (byte)r.Status; Wire.U16(o, 2, r.Length & 0xffff);
            if (o.Length >= 10) Wire.U16(o, 8, r.Length >> 16);
            link.Send(RedirType.BulkPacket, p.Id, o, incoming ? buffer.AsSpan(0, r.Length) : default);
        }
        IUsbDevice? d;
        lock (gate) d = device;
        if (d == null) { Reply(UsbStatus.IoError); return; }
        // A stream id is not zero only with bulk streams, which this end does not offer.
        if (endpoints[Wire.Index(ep)].Type != Wire.TypeBulk || Wire.U32(h, 4) != 0 || length > Wire.MaxBulkTransfer || (!incoming && p.Data.Length != length)) { Reply(UsbStatus.Invalid); return; }
        buffer = incoming ? new byte[length] : p.Data;
        Start(Wire.Index(ep), p.Id, token => d.Transfer(ep, buffer, token), Reply, 0, buffer.Length);
    }

    void InterruptOut(RedirPacket p)
    {
        var h = p.Header;
        byte ep = h[0];
        void Reply(UsbResult r)
        {
            var o = (byte[])h.Clone();
            o[1] = (byte)r.Status; Wire.U16(o, 2, r.Length);
            link.Send(RedirType.InterruptPacket, p.Id, o);
        }
        IUsbDevice? d;
        lock (gate) d = device;
        if (d == null) { Reply(UsbStatus.IoError); return; }
        if ((ep & 0x80) != 0 || endpoints[Wire.Index(ep)].Type != Wire.TypeInterrupt || p.Data.Length != Wire.U16(h, 2)) { Reply(UsbStatus.Invalid); return; }
        Start(Wire.Index(ep), p.Id, token => d.Transfer(ep, p.Data, token), Reply, 0, p.Data.Length);
    }

    /// <summary>
    /// Starts one transfer and arranges its answer. This runs on the reading task alone, so the device gets the
    /// transfers of an endpoint in the guest's order; each answer waits for the one before it on that endpoint.
    /// </summary>
    void Start(int index, ulong id, Func<CancellationToken, Task<UsbResult>> begin, Action<UsbResult> reply, int timeoutMs, int room)
    {
        var pending = new Pending(index, reply, new CancellationTokenSource(), Interlocked.Increment(ref started));
        Task<UsbResult> transfer;
        try { transfer = begin(pending.Cancel.Token); }
        catch (Exception e) { transfer = Task.FromException<UsbResult>(e); }
        if (timeoutMs > 0) pending.Cancel.CancelAfter(timeoutMs);
        lock (gate)
        {
            transfers[id] = pending;
            endpoints[index].Tail = Finish(endpoints[index].Tail, transfer, id, pending, room);
        }
    }

    async Task Finish(Task previous, Task<UsbResult> transfer, ulong id, Pending pending, int room)
    {
        // An answer that could not be sent must not hold up the endpoint's later ones.
        try { await previous.ConfigureAwait(false); } catch (Exception) { }
        UsbResult result;
        try { result = await transfer.ConfigureAwait(false); }
        // The guest's cancel and a device that left are answered where they happen; what is left is this end's own time limit.
        catch (OperationCanceledException) { result = UsbStatus.Timeout; }
        catch (Exception e) { log("A transfer failed: " + e.Message); result = UsbStatus.IoError; }
        if (result.Status == UsbStatus.Cancelled) result = result with { Status = UsbStatus.Timeout };
        if (result.Length < 0 || result.Length > room) result = result with { Length = Math.Clamp(result.Length, 0, room) };
        lock (gate)
        {
            if (!pending.Answered)
            {
                pending.Answered = true;
                if (transfers.TryGetValue(id, out var current) && current == pending) transfers.Remove(id);
                pending.Reply(result);
            }
        }
        pending.Cancel.Dispose();
    }

    void Cancel(ulong id)
    {
        Pending? pending;
        lock (gate)
        {
            // Not finding it is no error: the transfer may have been answered while the cancel was on its way.
            if (!transfers.Remove(id, out pending)) return;
            pending.Answered = true;
            pending.Reply(UsbStatus.Cancelled);
        }
        Abort(pending);
    }

    static void Abort(Pending pending)
    {
        try { pending.Cancel.Cancel(); } catch (ObjectDisposedException) { }
    }

    /// <summary>Answers everything in flight with <paramref name="status"/> and stops the receiving streams. The caller aborts what is returned, outside the lock.</summary>
    List<Pending> Abandon(UsbStatus status, bool streamsStalled)
    {
        var open = AnswerInOrder(_ => true, status);
        for (int i = 0; i < endpoints.Length; i++) StopStream(endpoints[i], Wire.Address(i), streamsStalled);
        return open;
    }

    // ---- Interrupt input: read all the time once the guest asks, as a host controller polls ----

    void StartReceiving(ulong id, byte ep)
    {
        lock (gate)
        {
            var e = endpoints[Wire.Index(ep)];
            var status = device == null ? UsbStatus.IoError : (ep & 0x80) == 0 || e.Type != Wire.TypeInterrupt ? UsbStatus.Invalid : UsbStatus.Success;
            if (status == UsbStatus.Success && e.Receiving == null)
            {
                e.Receiving = new CancellationTokenSource();
                _ = Receive(device!, e, ep, e.Receiving);
            }
            link.Send(RedirType.InterruptReceivingStatus, id, [(byte)status, ep]);
        }
    }

    void StopReceiving(ulong id, byte ep)
    {
        lock (gate)
        {
            StopStream(endpoints[Wire.Index(ep)], ep, false);
            link.Send(RedirType.InterruptReceivingStatus, id, [(byte)UsbStatus.Success, ep]);
        }
    }

    void StopStream(Endpoint e, byte ep, bool stalled)
    {
        if (e.Receiving == null) return;
        try { e.Receiving.Cancel(); } catch (ObjectDisposedException) { }
        e.Receiving = null;
        if (stalled) link.Send(RedirType.InterruptReceivingStatus, 0, [(byte)UsbStatus.Stall, ep]);
    }

    async Task Receive(IUsbDevice from, Endpoint e, byte ep, CancellationTokenSource running)
    {
        // One packet a transfer: QEMU's device puts a report together from the packets itself.
        var buffer = new byte[e.MaxPacket > 0 ? e.MaxPacket : 64];
        var token = running.Token;
        await Task.Yield();
        while (!token.IsCancellationRequested)
        {
            UsbResult result;
            try { result = await from.Transfer(ep, buffer, token).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            catch (Exception) { result = UsbStatus.IoError; }
            bool stalled = result.Status == UsbStatus.Stall;
            lock (gate)
            {
                if (e.Receiving != running) break;
                if (stalled)
                {
                    // QEMU's device starts the stream again when the guest next asks for input.
                    e.Receiving = null;
                    link.Send(RedirType.InterruptReceivingStatus, 0, [(byte)UsbStatus.Stall, ep]);
                }
                else if (link.Pending < StreamBacklog)
                {
                    int length = result.Status == UsbStatus.Success ? Math.Clamp(result.Length, 0, buffer.Length) : 0;
                    Span<byte> header = [ep, (byte)result.Status, (byte)length, (byte)(length >> 8)];
                    link.Send(RedirType.InterruptPacket, streamPacket++, header, buffer.AsSpan(0, length));
                }
            }
            if (stalled) { await Try(() => from.ClearHalt(ep, CancellationToken.None)).ConfigureAwait(false); break; }
            // An endpoint that only fails must not spin.
            if (result.Status != UsbStatus.Success) try { await Task.Delay(100, token).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
        }
        running.Dispose();
    }
}
