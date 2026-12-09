// SPDX-License-Identifier: GPL-2.0-or-later
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Weims.Usb.Redir;

namespace Weims.Usb.Devices;

/// <summary>
/// A physical device given to the guest through libusb0.sys as an upper filter of the device (the driver trial's
/// arrangement, docs plan 0.12): every request goes to the device's PDO, and Windows' own function driver above
/// it must be kept idle, its children disabled, by whoever set the filter. Transfers are overlapped I/O, so that
/// those of several endpoints are in flight together and those of one endpoint reach the device in the order
/// they were started.
/// </summary>
public sealed class Libusb0Device : IUsbDevice
{
    const int RequestLength = 24;
    const int ErrorIoPending = 997, ErrorOperationAborted = 995, ErrorDeviceNotConnected = 1167;
    readonly SafeFileHandle handle;
    readonly ThreadPoolBoundHandle bound;
    readonly string? instanceId;
    readonly byte[][] configurations;
    readonly TaskCompletionSource gone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly CancellationTokenSource closing = new();
    readonly Action<string> log;
    byte[] activeBytes = [];
    readonly List<byte> claimed = [];

    public UsbSpeed Speed { get; }
    public ReadOnlyMemory<byte> DeviceDescriptor { get; }
    public ReadOnlyMemory<byte> ActiveConfiguration => activeBytes;
    public Task Gone => gone.Task;

    /// <summary>
    /// Opens the libusb0 device at <paramref name="path"/> (\\.\libusb0-NNNN), reads its descriptors and has
    /// libusb0 select <paramref name="configuration"/>, the one Windows put the device in, so that libusb0 knows
    /// its pipes. <paramref name="instanceId"/>, when given, is watched: the device has gone once Windows no
    /// longer has it present.
    /// </summary>
    public Libusb0Device(string path, byte configuration, string? instanceId = null, Action<string>? log = null)
    {
        this.instanceId = instanceId;
        this.log = log ?? (_ => { });
        const uint GenericRead = 0x80000000, GenericWrite = 0x40000000, OpenExisting = 3, Overlapped = 0x40000000;
        handle = CreateFileW(path, GenericRead | GenericWrite, 0, 0, OpenExisting, Overlapped, 0);
        if (handle.IsInvalid) throw new IOException($"{path} could not be opened ({Marshal.GetLastWin32Error()})");
        bound = ThreadPoolBoundHandle.BindHandle(handle);
        var device = Descriptor(1, 0, 18);
        if (device.Length != 18) throw new IOException("the device descriptor could not be read");
        DeviceDescriptor = device;
        configurations = new byte[device[17]][];
        for (int i = 0; i < configurations.Length; i++)
        {
            var head = Descriptor(2, (byte)i, 9);
            configurations[i] = head.Length == 9 ? Descriptor(2, (byte)i, BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(2))) : [];
        }
        Speed = SpeedFromDescriptors();
        if (configuration != 0 && Select(configuration) != UsbStatus.Success) throw new IOException($"libusb0 could not select configuration {configuration}");
        _ = Watch();
    }

    // ---- what the host asks ----

    public Task<UsbStatus> SetConfiguration(byte value, CancellationToken token) => Task.Run(() => Select(value), token);

    public async Task<UsbStatus> SetInterface(byte number, byte alternate, CancellationToken token)
    {
        var (error, _) = await Io(Code(0x803, Buffered), Request(5000, number, alternate), default, token).ConfigureAwait(false);
        return error == 0 ? UsbStatus.Success : error == ErrorOperationAborted ? UsbStatus.Cancelled : UsbStatus.Stall;
    }

    public async Task<UsbResult> Control(UsbSetup setup, Memory<byte> data, CancellationToken token)
    {
        var request = new byte[RequestLength];
        BinaryPrimitives.WriteUInt32LittleEndian(request, 5000);
        request[4] = setup.RequestType; request[5] = setup.Request;
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(6), setup.Value);
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(8), setup.Index);
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(10), setup.Length);
        var room = data[..Math.Min(data.Length, setup.Length)];
        var (error, done) = await Io(setup.In ? Code(0x90B, OutDirect) : Code(0x90A, InDirect), request, room, token).ConfigureAwait(false);
        if (error == 0) return new(UsbStatus.Success, done);
        if (error == ErrorOperationAborted) return token.IsCancellationRequested ? UsbStatus.Cancelled : UsbStatus.Timeout;
        // A control request the device refuses ends in a stall of endpoint 0, which ends with the next setup.
        return Lost(error) ? UsbStatus.IoError : UsbStatus.Stall;
    }

    public async Task<UsbResult> Transfer(byte endpoint, Memory<byte> data, CancellationToken token)
    {
        bool incoming = (endpoint & 0x80) != 0;
        var (error, done) = await Io(incoming ? Code(0x80B, OutDirect) : Code(0x80A, InDirect), Request(0, endpoint, 0, 0, 0, 0), data, token).ConfigureAwait(false);
        if (error == 0) return new(UsbStatus.Success, done);
        if (error == ErrorOperationAborted && token.IsCancellationRequested) return UsbStatus.Cancelled;
        if (Lost(error)) return UsbStatus.IoError;
        // Whether the device halted the endpoint is its own to say: GET_STATUS of the endpoint.
        var status = new byte[2];
        var asked = await Control(new(0x82, 0, 0, endpoint, 2), status, CancellationToken.None).ConfigureAwait(false);
        bool halted = asked.Status == UsbStatus.Success && asked.Length == 2 && (status[0] & 1) != 0;
        log($"transfer on {endpoint:x2} failed ({error}){(halted ? ": the endpoint is halted" : "")}");
        return halted ? UsbStatus.Stall : UsbStatus.IoError;
    }

    public async Task<UsbStatus> ClearHalt(byte endpoint, CancellationToken token)
    {
        // libusb0's reset of a pipe clears the halt on the device and in Windows' record of the pipe.
        var (error, _) = await Io(Code(0x80E, Buffered), Request(5000, endpoint), default, token).ConfigureAwait(false);
        return error == 0 ? UsbStatus.Success : UsbStatus.Stall;
    }

    /// <summary>
    /// A guest's port reset does not reach the device: a reset under Windows' own function driver, and of an
    /// iOS device at all (upstream's finding), would change the device's state under its feet. The device keeps
    /// its address and configuration; the guest's next SET_CONFIGURATION finds it in it.
    /// </summary>
    public Task<UsbStatus> Reset(CancellationToken token) => Task.FromResult(UsbStatus.Success);

    public async ValueTask DisposeAsync()
    {
        closing.Cancel();
        CancelAll();
        foreach (var number in claimed.ToArray()) await Io(Code(0x816, Buffered), Request(5000, number), default, CancellationToken.None).ConfigureAwait(false);
        // A completion still to come runs on an I/O thread and frees its request through the binding: the binding
        // and the handle go only once none is left. A driver that never completes keeps them, rather than a
        // completion meeting a freed binding.
        if (await Drained(TimeSpan.FromSeconds(5)).ConfigureAwait(false)) { bound.Dispose(); handle.Dispose(); }
        else log($"{inFlight.Count} request(s) to the driver did not complete; the device's handle is left open");
        gone.TrySetResult();
    }

    // ---- configuration ----

    UsbStatus Select(byte value)
    {
        foreach (var number in claimed.ToArray()) Sync(Code(0x816, Buffered), Request(5000, number));
        claimed.Clear();
        if (Sync(Code(0x801, Buffered), Request(5000, value)) != 0) return UsbStatus.Stall;
        activeBytes = value == 0 ? [] : configurations.FirstOrDefault(c => c.Length >= 9 && c[5] == value) ?? [];
        foreach (var number in UsbConfiguration.Parse(activeBytes)?.Interfaces ?? [])
            if (Sync(Code(0x815, Buffered), Request(5000, number)) == 0) claimed.Add(number);
        log($"configuration {value}, interfaces claimed: {string.Join(' ', claimed)}");
        return UsbStatus.Success;
    }

    /// <summary>
    /// libusb0 1.4.0.2 does not answer its query for the speed. The descriptors tell it: a USB 3 device's
    /// endpoint 0 is 512 bytes (bMaxPacketSize0 9); a bulk endpoint of 512 bytes or an interrupt endpoint above
    /// 64 bytes is high speed; a device that has a device qualifier can run at high speed and is taken to.
    /// </summary>
    UsbSpeed SpeedFromDescriptors()
    {
        var d = DeviceDescriptor.Span;
        if (BinaryPrimitives.ReadUInt16LittleEndian(d[2..]) >= 0x0300 && d[7] == 9) return UsbSpeed.Super;
        foreach (var bytes in configurations)
            foreach (var e in UsbConfiguration.Parse(bytes)?.Settings.SelectMany(s => s.Endpoints) ?? [])
                if (e.Type == Wire.TypeBulk && (e.MaxPacketSize & 0x7ff) >= 512 || e.Type == Wire.TypeInterrupt && (e.MaxPacketSize & 0x7ff) > 64) return UsbSpeed.High;
        if (BinaryPrimitives.ReadUInt16LittleEndian(d[2..]) >= 0x0200 && Descriptor(6, 0, 10).Length == 10) return UsbSpeed.High;
        // Low speed is not told apart from full speed here; the devices that run at it (keyboards, mice) are not offered.
        return UsbSpeed.Full;
    }

    /// <summary>
    /// The device has gone once Windows no longer has it present, or has it again from a later arrival: a device
    /// that re-enumerates (an iPhone switching its mode) can be gone and back between two looks.
    /// </summary>
    async Task Watch()
    {
        if (instanceId == null) return;
        long arrival = Arrival(instanceId);
        try
        {
            while (!closing.IsCancellationRequested)
            {
                await Task.Delay(200, closing.Token).ConfigureAwait(false);
                if (CM_Locate_DevNodeW(out _, instanceId, 0) != 0) { log("the device left Windows"); gone.TrySetResult(); return; }
                long now = Arrival(instanceId);
                if (now != arrival) { log("the device arrived again in Windows"); gone.TrySetResult(); return; }
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>When Windows last saw the device arrive (DEVPKEY_Device_LastArrivalDate, a FILETIME), or 0.</summary>
    public static long Arrival(string instanceId)
    {
        if (CM_Locate_DevNodeW(out uint node, instanceId, 0) != 0) return 0;
        var key = new DevPropKey { Format = new Guid("83da6326-97a6-4088-9453-a1923f573b29"), Id = 102 };
        var value = new byte[8];
        uint size = 8;
        return CM_Get_DevNode_PropertyW(node, ref key, out uint type, value, ref size, 0) == 0 && type == 0x10 && size == 8 ? BitConverter.ToInt64(value) : 0;
    }

    public static bool Present(string instanceId) => CM_Locate_DevNodeW(out _, instanceId, 0) == 0;

    [StructLayout(LayoutKind.Sequential)]
    struct DevPropKey { public Guid Format; public uint Id; }
    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    static extern uint CM_Get_DevNode_PropertyW(uint node, ref DevPropKey key, out uint type, byte[] buffer, ref uint size, uint flags);

    /// <summary>
    /// Whether an error says the device is no longer there, and if so marks it gone at once: a guest answered
    /// with errors submits its reads again at once, hundreds in the 200 ms before <see cref="Watch"/> would look
    /// (seen when an iPhone's cable was pulled: libusb0 answers error 22 for the device it lost).
    /// </summary>
    bool Lost(int error)
    {
        if (error is not (ErrorDeviceNotConnected or 2 or 21 or 22 or 433)) return false;
        if (gone.TrySetResult()) log($"the device is no longer there (error {error})");
        return true;
    }

    // ---- libusb0's requests ----

    static uint Code(int function, int method) => (0x22u << 16) | ((uint)function << 2) | (uint)method;
    const int Buffered = 0, InDirect = 1, OutDirect = 2;

    static byte[] Request(int timeout, params uint[] fields)
    {
        var r = new byte[RequestLength];
        BinaryPrimitives.WriteUInt32LittleEndian(r, (uint)timeout);
        for (int i = 0; i < fields.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(4 + 4 * i), fields[i]);
        return r;
    }

    byte[] Descriptor(byte type, byte index, int length)
    {
        var data = new byte[length];
        var (error, done) = Io(Code(0x809, Buffered), Request(5000, type, index, 0, 0), data, CancellationToken.None).GetAwaiter().GetResult();
        return error == 0 ? data[..done] : [];
    }

    int Sync(uint code, byte[] request) => Io(code, request, default, CancellationToken.None).GetAwaiter().GetResult().Error;

    sealed unsafe class Pending
    {
        public required TaskCompletionSource<(int Error, int Done)> Done;
        public System.Buffers.MemoryHandle Pin;
        public NativeOverlapped* Overlapped;
        public CancellationTokenRegistration Registration;
        public bool Finished;
    }

    unsafe void CancelAll() => CancelIoEx(handle, null);

    /// <summary>The requests handed to the driver whose completion has not come back yet.</summary>
    readonly System.Collections.Concurrent.ConcurrentDictionary<Pending, byte> inFlight = new();

    /// <summary>
    /// Waits until every request handed to the driver has completed, as each completion is run on an I/O thread
    /// and must still find the handle bound; true if they all did within the time.
    /// </summary>
    async Task<bool> Drained(TimeSpan time)
    {
        try { await Task.WhenAll(inFlight.Keys.Select(p => (Task)p.Done.Task)).WaitAsync(time).ConfigureAwait(false); return true; }
        catch (TimeoutException) { return false; }
    }

    /// <summary>One DeviceIoControl, overlapped: the Win32 error (0 for none) and the bytes moved.</summary>
    unsafe Task<(int Error, int Done)> Io(uint code, byte[] request, Memory<byte> data, CancellationToken token)
    {
        var p = new Pending { Done = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        p.Pin = data.Pin();
        inFlight[p] = 0;
        p.Overlapped = bound.AllocateNativeOverlapped((error, bytes, overlapped) =>
        {
            var q = (Pending)ThreadPoolBoundHandle.GetNativeOverlappedState(overlapped)!;
            lock (q) { q.Finished = true; }
            q.Registration.Dispose();
            bound.FreeNativeOverlapped(overlapped);
            q.Pin.Dispose();
            inFlight.TryRemove(q, out _);
            q.Done.TrySetResult(((int)error, (int)bytes));
        }, p, request);
        bool ok;
        int last;
        fixed (byte* input = request)
        {
            ok = DeviceIoControl(handle, code, input, request.Length, (byte*)p.Pin.Pointer, data.Length, null, p.Overlapped);
            last = Marshal.GetLastWin32Error();
        }
        if (!ok && last != ErrorIoPending)
        {
            // Failed at once: no completion will be queued.
            lock (p) { p.Finished = true; }
            bound.FreeNativeOverlapped(p.Overlapped);
            p.Pin.Dispose();
            inFlight.TryRemove(p, out _);
            return Task.FromResult((last, 0));
        }
        if (token.CanBeCanceled)
            p.Registration = token.Register(() => { lock (p) { if (!p.Finished) CancelIoEx(handle, p.Overlapped); } });
        return p.Done.Task;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    static extern unsafe bool DeviceIoControl(SafeFileHandle device, uint code, byte* input, int inputLength, byte* output, int outputLength, int* returned, NativeOverlapped* overlapped);
    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    static extern unsafe bool CancelIoEx(SafeFileHandle file, NativeOverlapped* overlapped);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern uint CM_Locate_DevNodeW(out uint node, string id, uint flags);
}
