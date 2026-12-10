// SPDX-License-Identifier: GPL-2.0-or-later
// USB passthrough: the usbredir protocol and its host, against simulated devices. No hardware and no driver is
// touched. With a runtime folder as argument (one whose QEMU has usb-redir), the host is also run against that
// QEMU, whose firmware boots from the simulated stick; no guest system is involved.
using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using Weims.Usb.Devices;
using Weims.Usb.Redir;

// "--devices" lists this computer's USB devices as Manager would, with serial numbers left out; nothing is opened.
if (args is ["--devices"])
{
    foreach (var d in Weims.Core.UsbHost.List())
        Console.WriteLine($"{d.Ids}  {d.Kind,-28} {d.Name,-40} service={d.Service,-10} serial={(d.HasSerial ? "yes" : "no"),-3} removable={(d.Removable ? "yes" : "no"),-3} usb-classes=[{string.Join(' ', d.InterfaceClasses.Select(c => c.ToString("x2")))}] windows=[{string.Join(' ', d.Classes)}] at {d.Location}{(d.Refusal == null ? "" : "  -- not offered")}");
    return;
}
// "--disks" lists this computer's disks as the disk helper sees them, instance IDs masked; nothing is read or written.
if (args is ["--disks"]) { DiskTargetTests.Print(); return; }
// "libusb0 VID:PID [scsi [write BLOCK]]" talks to a real device through libusb0.sys (the driver trial); it needs
// that driver attached to the device, which the trial's elevated script does.
if (args.Length == 3 && args[0] == "libusb0" && args[2] == "device")
{
    Environment.ExitCode = await Libusb0Probe.RunDevice(args[1].ToLowerInvariant());
    return;
}
if (args.Length >= 2 && args[0] == "libusb0")
{
    Environment.ExitCode = Libusb0Probe.Run(args[1], args.Length > 2 && args[2] == "scsi", args.Length > 4 && args[3] == "write" ? long.Parse(args[4]) : 0);
    return;
}
// "ports CONFIG [close PORT]" lists the guest USB ports a running VM has, or closes one.
if (args.Length >= 2 && args[0] == "ports")
{
    var vm = Weims.Core.VmConfig.Load(args[1]);
    if (args.Length == 4 && args[2] == "close") { await Weims.Core.UsbPorts.Close(vm, int.Parse(args[3])); Console.WriteLine($"port {args[3]} closed"); }
    Console.WriteLine("guest USB ports open: " + string.Join(' ', await Weims.Core.UsbPorts.Opened(vm)));
    return;
}
// "forward CONFIG PORT VID:PID STOPFILE" gives a running VM a real device through libusb0.sys (attached as the
// driver trial attaches it), on a guest port made for it, until STOPFILE appears, the VM ends or the device leaves.
if (args.Length == 5 && args[0] == "forward")
{
    var vm = Weims.Core.VmConfig.Load(args[1]);
    int port = int.Parse(args[2]);
    string ids = args[3].ToLowerInvariant(), stopFile = args[4];
    void Log(string m) => Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {m}");
    var host = Weims.Core.UsbHost.List().Where(d => d.Ids == ids).ToList();
    if (host.Count != 1) { Log($"expected one {ids} in Windows, found {host.Count}"); Environment.ExitCode = 1; return; }
    string instance = host[0].InstanceId;
    string? Libusb0Path() => Libusb0.List().Where(d => $"{System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(d.Descriptor.AsSpan(8)):x4}:{System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(d.Descriptor.AsSpan(10)):x4}" == ids).Select(d => d.Path).FirstOrDefault();
    File.Delete(stopFile);
    using var stop = new CancellationTokenSource();
    _ = Task.Run(async () => { while (!stop.IsCancellationRequested && !File.Exists(stopFile)) await Task.Delay(250); stop.Cancel(); });
    string path = await Weims.Core.UsbPorts.Open(vm, port);
    try
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), stop.Token);
        await using var link = await RedirLink.Open(new NetworkStream(socket, ownsSocket: true), "Weims USB forward", stop.Token);
        var redir = new RedirHost(link, m => Log("host: " + m));
        redir.Rejected += () => Log("QEMU refused the device.");
        var running = redir.Run(stop.Token);
        Log($"guest port {port} ready ({link.PeerVersion}); {stopFile} unplugs");
        // The device is given, and given again each time it comes back (a re-enumeration, a replug), until the stop.
        for (int round = 1; !stop.IsCancellationRequested && !running.IsCompleted; round++)
        {
            string? libusb = null;
            var waited = System.Diagnostics.Stopwatch.StartNew();
            while (!stop.IsCancellationRequested && !running.IsCompleted && (!Libusb0Device.Present(instance) || (libusb = Libusb0Path()) == null))
                await Task.Delay(100).ContinueWith(_ => { });
            if (libusb == null) break;
            Libusb0Device device;
            try
            {
                byte configuration;
                using (var probe = Libusb0.Open(libusb)) configuration = probe.GetConfiguration();
                device = new Libusb0Device(libusb, configuration, instance, Log);
                var d = device.DeviceDescriptor.Span;
                Log($"round {round}: {ids} through {libusb} after {waited.ElapsedMilliseconds} ms: speed {device.Speed}, USB {d[3]:x}.{d[2]:x2}, {d[17]} configuration(s), in configuration {configuration}");
            }
            catch (Exception e) { Log($"round {round}: the device could not be opened yet: {e.Message}"); await Task.Delay(300); continue; }
            redir.Attach(device);
            await Task.WhenAny(device.Gone, running, Task.Delay(Timeout.Infinite, stop.Token).ContinueWith(_ => { }));
            redir.Detach(device);
            await device.DisposeAsync();
            Log(stop.IsCancellationRequested ? "stopping" : $"round {round}: the device has gone; waiting for it to come back");
        }
        stop.Cancel();
        try { await running; } catch (OperationCanceledException) { }
        Log("forwarding ended");
    }
    finally { try { await Weims.Core.UsbPorts.Close(vm, port); } catch (Exception e) { Log("The port was not closed: " + e.Message); } }
    return;
}
// "serve CONFIG PORT IMAGE [ro]" gives a running VM the simulated stick over an image file, on a guest port made
// for it, until Ctrl+C, until a file named IMAGE.unplug appears (for a run with no console), or until the VM ends.
// This is how the host is tried against a real guest system.
if (args.Length >= 4 && args[0] == "serve")
{
    var vm = Weims.Core.VmConfig.Load(args[1]);
    int port = int.Parse(args[2]);
    bool readOnly = args.Length > 4;
    using var file = new FileStream(args[3], FileMode.Open, readOnly ? FileAccess.Read : FileAccess.ReadWrite, FileShare.Read);
    string path = await Weims.Core.UsbPorts.Open(vm, port);
    using var stop = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
    string unplug = args[3] + ".unplug";
    File.Delete(unplug);
    _ = Task.Run(async () => { while (!stop.IsCancellationRequested && !File.Exists(unplug)) await Task.Delay(250); stop.Cancel(); });
    try
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), stop.Token);
        await using var link = await RedirLink.Open(new NetworkStream(socket, ownsSocket: true), "Weims USB test stick", stop.Token);
        var disk = new SimDisk(file, readOnly);
        await disk.SetConfiguration(1, default);
        var host = new RedirHost(link, m => Console.WriteLine("host: " + m));
        host.Rejected += () => Console.WriteLine("QEMU refused the device.");
        host.Attach(disk);
        Console.WriteLine($"Serving {args[3]} on guest port {port} ({link.PeerVersion}). Ctrl+C unplugs.");
        try { await host.Run(stop.Token); } catch (OperationCanceledException) { }
        Console.WriteLine("Commands the stick saw: " + string.Join(' ', disk.Commands.GroupBy(c => c).Select(g => $"{g.Key:x2}x{g.Count()}")));
    }
    finally { try { await Weims.Core.UsbPorts.Close(vm, port); } catch (Exception e) { Console.WriteLine("The port was not closed: " + e.Message); } }
    return;
}
// "nbd-bench RUNTIME QEMU-NBD-FOLDER FILE" measures the NBD server against upstream's qemu-nbd with the runtime's qemu-img bench (FILE is written to).
if (args.Length == 4 && args[0] == "nbd-bench")
{
    await NbdInterop.Bench(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]), Path.GetFullPath(args[3]));
    return;
}
// "disk-k WORK [RUNTIME]" runs group K (administrator; a VHD made in WORK); "disk-k-child" is its helper stand-in.
if (args.Length >= 2 && args[0] == "disk-k") { Environment.ExitCode = await DiskHoldTests.Run(Path.GetFullPath(args[1]), args.Length > 2 ? args[2] : null); return; }
if (args.Length == 5 && args[0] == "disk-k-child") { Environment.ExitCode = DiskHoldTests.Child(int.Parse(args[1]), args[2], args[3], args[4]); return; }
// "g-driver CONFIG SHARE-FOLDER IMAGE-FOLDER GIB VARIANT..." gives a running VM virtual USB disks one after another for the guest script (group G).
if (args.Length >= 6 && args[0] == "g-driver") { Environment.ExitCode = await GuestDiskTests.Run(args[1], args[2], args[3], args[5..], long.Parse(args[4])); return; }
int passed = 0;
void Check(bool ok, string name) { if (!ok) throw new Exception("FAIL: " + name); Console.WriteLine("PASS " + name); passed++; }
async Task<bool> Eventually(Func<bool> condition, int milliseconds = 3000)
{
    long until = Environment.TickCount64 + milliseconds;
    while (!condition()) { if (Environment.TickCount64 > until) return false; await Task.Delay(5); }
    return true;
}
var hostLog = new List<string>();
async Task<(Guest Guest, RedirHost Host, RedirLink Link, Task Run)> Session(RedirCaps caps = Guest.Qemu, int controlTimeout = 5000)
{
    var (a, b) = Guest.Pair();
    var opening = RedirLink.Open(a, "Weims test host", default);
    var guest = await Guest.Open(b, caps);
    var link = await opening;
    var host = new RedirHost(link, m => { lock (hostLog) hostLog.Add(m); }) { ControlTimeoutMs = controlTimeout };
    return (guest, host, link, host.Run(default));
}
static MemoryStream Image(int blocks)
{
    var bytes = new byte[blocks * SimDisk.Block];
    for (int b = 0; b < blocks; b++) for (int i = 0; i < SimDisk.Block; i++) bytes[b * SimDisk.Block + i] = (byte)(b * 7 + i);
    var stream = new MemoryStream();
    stream.Write(bytes); stream.Position = 0;
    return stream;
}
uint tag = 100;
byte[] Cbw(byte[] cdb, int length, bool toHost, out uint used)
{
    var cbw = new byte[31];
    used = ++tag;
    BinaryPrimitives.WriteUInt32LittleEndian(cbw, 0x43425355); BinaryPrimitives.WriteUInt32LittleEndian(cbw.AsSpan(4), used);
    BinaryPrimitives.WriteUInt32LittleEndian(cbw.AsSpan(8), (uint)length);
    cbw[12] = (byte)(toHost ? 0x80 : 0); cbw[14] = (byte)cdb.Length;
    cdb.CopyTo(cbw, 15);
    return cbw;
}
// One SCSI command over the bulk-only transport, as a guest's driver runs it, with the halt cleared where the stick halts.
async Task<(UsbStatus Data, byte[] Bytes, byte Status, uint Residue)> Scsi(Guest g, byte[] cdb, int length, bool toHost = true, byte[]? send = null)
{
    var sent = await g.BulkOut(0x02, Cbw(cdb, length, toHost, out uint used));
    if (sent.Status != UsbStatus.Success) throw new Exception("FAIL: the command block was not taken: " + sent.Status);
    var data = (Status: UsbStatus.Success, Data: Array.Empty<byte>());
    if (toHost && length > 0)
    {
        data = await g.BulkIn(0x81, length);
        if (data.Status == UsbStatus.Stall && (await g.Control(0x02, 1, 0, 0x81, 0)).Status != UsbStatus.Success) throw new Exception("FAIL: the halt was not cleared");
    }
    else if (send != null && (await g.BulkOut(0x02, send)).Status != UsbStatus.Success) throw new Exception("FAIL: the data was not taken");
    var csw = await g.BulkIn(0x81, 13);
    if (csw.Status != UsbStatus.Success || csw.Data.Length != 13 || BinaryPrimitives.ReadUInt32LittleEndian(csw.Data) != 0x53425355 || BinaryPrimitives.ReadUInt32LittleEndian(csw.Data.AsSpan(4)) != used)
        throw new Exception("FAIL: no status block for the command");
    return (data.Status, data.Data, csw.Data[12], BinaryPrimitives.ReadUInt32LittleEndian(csw.Data.AsSpan(8)));
}
static byte[] Rw10(byte op, uint lba, ushort count)
{
    var cdb = new byte[10];
    cdb[0] = op; BinaryPrimitives.WriteUInt32BigEndian(cdb.AsSpan(2), lba); BinaryPrimitives.WriteUInt16BigEndian(cdb.AsSpan(7), count);
    return cdb;
}

// ---- The wire ----
{
    Check(Wire.Index(0x81) == 17 && Wire.Index(0x02) == 2 && Wire.Index(0x8f) == 31 && Wire.Address(17) == 0x81 && Wire.Address(2) == 0x02 && Wire.Address(0) == 0,
        "endpoint addresses map to the protocol's table of 32 and back");
    var (versionText, capabilityWords) = Wire.Hello("Weims", RedirLink.Capabilities);
    var hello = Wire.Frame(RedirType.Hello, 0, versionText, capabilityWords, 12);
    Check(hello.Length == 80 && hello.AsSpan(0, 12).SequenceEqual<byte>([0, 0, 0, 0, 68, 0, 0, 0, 0, 0, 0, 0]) && Encoding.ASCII.GetString(hello, 12, 5) == "Weims"
        && hello.AsSpan(17, 59).IndexOfAnyExcept((byte)0) < 0 && hello.AsSpan(76).SequenceEqual<byte>([0x76, 0, 0, 0]),
        "hello on the wire: a header with a 32-bit id, 64 bytes of version text, one capability word");
    Check(Wire.Hello(new string('v', 200), RedirCaps.None).Header[63] == 0, "a version text longer than its field still ends in a zero");
    var bulk = Wire.Frame(RedirType.BulkPacket, 0x1122334455667788, [0x81, 0, 0x45, 0x23, 0, 0, 0, 0, 0x01, 0], [0xaa, 0xbb], 16);
    Check(bulk.AsSpan().SequenceEqual<byte>([0x65, 0, 0, 0, 12, 0, 0, 0, 0x88, 0x77, 0x66, 0x55, 0x44, 0x33, 0x22, 0x11, 0x81, 0, 0x45, 0x23, 0, 0, 0, 0, 0x01, 0, 0xaa, 0xbb]),
        "a bulk packet on the wire: type 101, the length of what follows the header, a 64-bit id, little-endian throughout");
    var ours = RedirLink.Capabilities;
    Check(Wire.HeaderLength(ours, Guest.Qemu) == 16 && Wire.TypeHeaderLength(RedirType.DeviceConnect, ours, Guest.Qemu) == 10 && Wire.TypeHeaderLength(RedirType.EpInfo, ours, Guest.Qemu) == 160
        && Wire.TypeHeaderLength(RedirType.BulkPacket, ours, Guest.Qemu) == 10 && Wire.TypeHeaderLength(RedirType.InterfaceInfo, ours, Guest.Qemu) == 132,
        "against QEMU's capabilities: 64-bit ids, the device's version, endpoint sizes without stream counts, 32-bit bulk lengths");
    Check(Wire.HeaderLength(ours, RedirCaps.None) == 12 && Wire.TypeHeaderLength(RedirType.DeviceConnect, ours, RedirCaps.None) == 8 && Wire.TypeHeaderLength(RedirType.EpInfo, ours, RedirCaps.None) == 96
        && Wire.TypeHeaderLength(RedirType.BulkPacket, ours, RedirCaps.None) == 8 && Wire.TypeHeaderLength(RedirType.EpInfo, Guest.Qemu, Guest.Qemu) == 288,
        "a capability changes a packet's layout only when both ends have it");
    Check(Wire.TypeHeaderLength((RedirType)57, ours, ours) < 0 && Wire.TypeHeaderLength(RedirType.ControlPacket, ours, ours) == 10 && Wire.TypeHeaderLength(RedirType.Reset, ours, ours) == 0, "an unknown packet type has no layout");
    var parsed = UsbConfiguration.Parse([9, 2, 32, 0, 1, 1, 0, 0x80, 250, 9, 4, 0, 0, 2, 8, 6, 0x50, 0, 7, 5, 0x81, 2, 0, 2, 0, 7, 5, 0x02, 2, 0, 2, 0])!;
    Check(parsed.Value == 1 && parsed.Interfaces.SequenceEqual([(byte)0]) && parsed.Find(0, 0) is { Class: 8, SubClass: 6, Protocol: 0x50, Endpoints.Count: 2 } && parsed.Find(0, 0)!.Endpoints[0] is { Address: 0x81, Type: 2, MaxPacketSize: 512 },
        "a configuration descriptor is taken apart into interfaces, settings and endpoints");
    Check(UsbConfiguration.Parse([9, 2, 32, 0, 1, 1, 0, 0x80, 250, 9, 4, 0, 0, 2, 8, 6, 0x50, 0, 0, 5, 0x81, 2])!.Find(0, 0)!.Endpoints.Count == 0 && UsbConfiguration.Parse([1, 2, 3]) == null && UsbConfiguration.Parse(default) == null,
        "a descriptor with a zero length inside, or cut short, ends the parse without a loop or an exception");
}

// ---- The connection ----
{
    var (a, b) = Guest.Pair();
    var opening = RedirLink.Open(a, "Weims test host", default);
    var guest = await Guest.Open(b);
    var link = await opening;
    Check(link.Peer == Guest.Qemu && link.PeerVersion == "qemu usb-redir guest test" && guest.Link.Peer == RedirLink.Capabilities && guest.Link.PeerVersion == "Weims test host",
        "each end learns the other's version and capabilities from its hello");
    guest.Tell(RedirType.CancelDataPacket, 0x1_0000_0001);
    Check(await link.Read(default) is { Type: RedirType.CancelDataPacket, Id: 0x1_0000_0001 }, "an id above 32 bits arrives whole when both ends have 64-bit ids");
    bool refused = false;
    try { link.Send(RedirType.BulkPacket, 1, new byte[8]); } catch (ArgumentException) { refused = true; }
    Check(refused, "a packet whose header has another length than the capabilities give is not sent");
    await guest.DisposeAsync();
    Check(await link.Read(default) == null, "the peer closing between two packets is the end of the connection, not an error");
    await link.DisposeAsync();
}
{
    // A peer written by hand: its hello, then packets that are not valid.
    async Task<Exception?> After(byte[] bytes)
    {
        var (a, b) = Guest.Pair();
        var (v, c) = Wire.Hello("raw", Guest.Qemu);
        await b.WriteAsync(Wire.Frame(RedirType.Hello, 0, v, c, 12));
        await b.WriteAsync(bytes); await b.FlushAsync();
        b.Dispose();
        await using var link = await RedirLink.Open(a, "Weims test host", default);
        try { await link.Read(default); return null; } catch (Exception e) { return e; }
    }
    byte[] Header(uint type, uint length) { var h = new byte[16]; Wire.U32(h, 0, type); Wire.U32(h, 4, length); return h; }
    Check(await After(Header(101, Wire.MaxPacket + 1)) is InvalidDataException, "a packet longer than the protocol allows is refused before any of it is read");
    Check(await After(Header(101, 4)) is InvalidDataException, "a packet shorter than its type's header is refused");
    Check(await After(Header(57, 0)) is InvalidDataException, "a packet of an unknown type is refused");
    Check(await After([.. Header(101, 12), 1, 2, 3]) is EndOfStreamException && await After([1, 2, 3]) is EndOfStreamException, "a connection that ends inside a packet is an error");
    var (x, y) = Guest.Pair();
    await y.WriteAsync(Wire.Frame(RedirType.Reset, 0, default, default, 12)); await y.FlushAsync();
    bool notHello = false;
    try { await RedirLink.Open(x, "Weims test host", default); } catch (InvalidDataException) { notHello = true; }
    Check(notHello, "a peer that does not begin with a hello is refused");
}

// ---- A stick: what the guest is shown, control and bulk transfers ----
{
    var (guest, host, link, run) = await Session();
    var image = Image(2048);
    var disk = new SimDisk(image);
    host.Attach(disk);
    var interfaces = await guest.Event(RedirType.InterfaceInfo);
    var eps = await guest.Event(RedirType.EpInfo);
    var connect = await guest.Event(RedirType.DeviceConnect);
    Check(Wire.U32(interfaces.Header, 0) == 0 && eps.Header.Length == 160 && eps.Header[0] == 0 && eps.Header[16] == 0 && eps.Header[17] == 255 && eps.Header[2] == 255,
        "a device in no configuration is shown with no interface and its control endpoint alone");
    Check(connect.Header.AsSpan().SequenceEqual<byte>([2, 0, 0, 0, 0x09, 0x12, 0x01, 0x00, 0x00, 0x01]) && host.Presented, "the device is announced with its speed, class, vendor, product and version");
    var types = guest.Log.Select(p => p.Type).ToList();
    Check(types.IndexOf(RedirType.InterfaceInfo) < types.IndexOf(RedirType.DeviceConnect) && types.IndexOf(RedirType.EpInfo) < types.IndexOf(RedirType.DeviceConnect),
        "interfaces and endpoints are told before the device is announced, as QEMU's device needs them");
    var descriptor = await guest.Control(0x80, 6, 0x0100, 0, 18);
    Check(descriptor.Status == UsbStatus.Success && descriptor.Data.AsSpan().SequenceEqual(disk.DeviceDescriptor.Span), "a control transfer in: the device descriptor");
    var shortRead = await guest.Control(0x80, 6, 0x0200, 0, 9);
    Check(shortRead.Status == UsbStatus.Success && shortRead.Data.Length == 9 && shortRead.Data[2] == 32, "a control transfer returns no more than the guest asked for");
    var text = await guest.Control(0x80, 6, 0x0302, 0x0409, 255);
    Check(text.Status == UsbStatus.Success && Encoding.Unicode.GetString(text.Data, 2, text.Data.Length - 2) == "Test Disk", "a control transfer shorter than the room for it carries its own length");
    Check((await guest.Control(0x80, 6, 0x0600, 0, 10)).Status == UsbStatus.Stall, "a request the device refuses is a stall to the guest");
    guest.Log.Clear();
    var configured = await guest.SetConfiguration(1);
    interfaces = await guest.Event(RedirType.InterfaceInfo); eps = await guest.Event(RedirType.EpInfo);
    Check(configured == (UsbStatus.Success, (byte)1) && Wire.U32(interfaces.Header, 0) == 1 && interfaces.Header[4] == 0 && interfaces.Header[36] == 8 && interfaces.Header[68] == 6 && interfaces.Header[100] == 0x50,
        "setting the configuration tells the guest the interface with its class");
    Check(eps.Header[17] == 2 && eps.Header[2] == 2 && eps.Header[1] == 255 && eps.Header[64 + 17] == 0 && Wire.U16(eps.Header, 96 + 2 * 17) == 512 && Wire.U16(eps.Header, 96 + 2 * 2) == 512,
        "and its two bulk endpoints with their packet size");
    types = guest.Log.Select(p => p.Type).ToList();
    Check(types.IndexOf(RedirType.EpInfo) >= 0 && types.IndexOf(RedirType.EpInfo) < types.IndexOf(RedirType.ConfigurationStatus), "the endpoints are told before the configuration's answer, so the guest's next transfer finds them");
    var asked = await guest.Ask(RedirType.GetConfiguration, []);
    Check(asked.Type == RedirType.ConfigurationStatus && asked.Header[0] == 0 && asked.Header[1] == 1, "the configuration can be asked for");
    Check(await guest.Control(0xa1, 0xfe, 0, 0, 1) is (UsbStatus.Success, [0]), "a class request reaches the device: the stick has one unit");

    var inquiry = await Scsi(guest, [0x12, 0, 0, 0, 36, 0], 36);
    Check(inquiry.Status == 0 && inquiry.Bytes.Length == 36 && Encoding.ASCII.GetString(inquiry.Bytes, 8, 5) == "Weims" && inquiry.Residue == 0, "a command with data in: bulk out, bulk in, bulk in");
    var capacity = await Scsi(guest, [0x25, 0, 0, 0, 0, 0, 0, 0, 0, 0], 8);
    Check(BinaryPrimitives.ReadUInt32BigEndian(capacity.Bytes) == 2047 && BinaryPrimitives.ReadUInt32BigEndian(capacity.Bytes.AsSpan(4)) == 512, "the stick's size is read");
    var read = await Scsi(guest, Rw10(0x28, 5, 64), 64 * 512);
    Check(read.Status == 0 && read.Bytes.AsSpan().SequenceEqual(image.GetBuffer().AsSpan(5 * 512, 64 * 512)), "64 blocks are read in one bulk transfer, byte for byte");
    var fresh = new byte[8 * 512];
    Random.Shared.NextBytes(fresh);
    var written = await Scsi(guest, Rw10(0x2a, 100, 8), fresh.Length, false, fresh);
    Check(written.Status == 0 && written.Residue == 0 && image.GetBuffer().AsSpan(100 * 512, fresh.Length).SequenceEqual(fresh), "blocks are written: bulk out carries the data to the device");
    Check((await Scsi(guest, Rw10(0x28, 100, 8), fresh.Length)).Bytes.AsSpan().SequenceEqual(fresh), "and read back");

    // The guest's controller queues transfers: the read of the data and the read of the status are both in flight.
    await guest.BulkOut(0x02, Cbw(Rw10(0x28, 0, 4), 4 * 512, true, out uint queuedTag));
    var first = guest.BeginIn(0x81, 4 * 512); var second = guest.BeginIn(0x81, 13);
    var (dataPacket, statusPacket) = (await first.Answer, await second.Answer);
    var order = guest.Log.Where(p => p.Id == first.Id || p.Id == second.Id).Select(p => p.Id).ToList();
    Check(dataPacket.Data.AsSpan().SequenceEqual(image.GetBuffer().AsSpan(0, 4 * 512)) && statusPacket.Data.Length == 13 && BinaryPrimitives.ReadUInt32LittleEndian(statusPacket.Data.AsSpan(4)) == queuedTag
        && order.SequenceEqual([first.Id, second.Id]), "two transfers queued on one endpoint get the device's data in the order they were started, and are answered in that order");

    var failed = await Scsi(guest, Rw10(0x28, 5000, 1), 512);
    Check(failed.Data == UsbStatus.Stall && failed.Status == 1 && failed.Residue == 512, "a command that fails halts bulk in; the guest clears the halt through the host and reads the failed status");
    var sense = await Scsi(guest, [0x03, 0, 0, 0, 18, 0], 18);
    Check(sense.Bytes[2] == 5 && sense.Bytes[12] == 0x21, "the reason is read afterwards: the transport works again after the halt");
    Check((await Scsi(guest, [0x00, 0, 0, 0, 0, 0], 0)).Status == 0, "a command without data: bulk out, bulk in");
    Check((await guest.BulkOut(0x02, [])).Status == UsbStatus.Stall && disk.Input.Halted, "an empty bulk out reaches the device as a transfer of its own (here: not a command, so the stick halts)");
    await guest.Control(0x21, 0xff, 0, 0, 0); await guest.Control(0x02, 1, 0, 0x81, 0); await guest.Control(0x02, 1, 0, 0x02, 0);
    Check((await Scsi(guest, [0x00, 0, 0, 0, 0, 0], 0)).Status == 0, "after the transport's reset and both halts cleared the stick answers again");

    // ---- Cancelling ----
    var waitingRead = guest.BeginIn(0x81, 512);
    Check(await Eventually(() => disk.Input.Waiting == 1), "a read with nothing to read stays with the device");
    guest.Tell(RedirType.CancelDataPacket, waitingRead.Id);
    var cancelled = await waitingRead.Answer;
    Check(cancelled.Header[1] == (byte)UsbStatus.Cancelled && cancelled.Data.Length == 0 && await Eventually(() => disk.Input.Waiting == 0), "a cancelled transfer is answered as cancelled, once, and the device's read is aborted");
    guest.Tell(RedirType.CancelDataPacket, 0x7777);
    Check(await guest.Quiet(RedirType.BulkPacket, 100), "cancelling what is not in flight is answered with nothing");
    Check((await Scsi(guest, [0x12, 0, 0, 0, 36, 0], 36)).Bytes.Length == 36, "the next command's data goes to the next read, not to the cancelled one");

    // ---- Requests that are not valid ----
    Check((await guest.BulkIn(0x83, 64)).Status == UsbStatus.Invalid && (await guest.BulkOut(0x01, [1])).Status == UsbStatus.Invalid, "a bulk transfer on an endpoint the device does not have is refused");
    var streamHeader = guest.BulkHeader(0x81, 64); streamHeader[4] = 1;
    Check((await guest.Ask(RedirType.BulkPacket, streamHeader)).Header[1] == (byte)UsbStatus.Invalid, "a bulk transfer on a stream is refused: streams are not offered");
    var wrongEndpoint = Guest.ControlHeader(0x80, 6, 0x0100, 0, 18); wrongEndpoint[0] = 0x81;
    Check((await guest.Ask(RedirType.ControlPacket, wrongEndpoint)).Header[3] == (byte)UsbStatus.Invalid, "a control transfer on a bulk endpoint is refused");
    var iso = await guest.Ask(RedirType.StartIsoStream, [0x81, 1, 1]);
    Check(iso.Type == RedirType.IsoStreamStatus && iso.Header[0] == (byte)UsbStatus.IoError && iso.Header[1] == 0x81, "an isochronous stream is answered as failed: not carried yet");
    Check((await guest.Ask(RedirType.StartInterruptReceiving, [0x81])).Header[0] == (byte)UsbStatus.Invalid, "interrupt receiving on a bulk endpoint is refused");

    // ---- The same configuration again, a reset, the device leaving ----
    int before = disk.ConfigurationsSet;
    Check(await guest.SetConfiguration(1) == (UsbStatus.Success, (byte)1) && disk.ConfigurationsSet == before + 1, "setting the configuration the device is in is still asked of the device");
    Check(await guest.SetConfiguration(9) == (UsbStatus.Stall, (byte)1), "a configuration the device does not have: its refusal, and the configuration it stays in");
    waitingRead = guest.BeginIn(0x81, 512);
    await Eventually(() => disk.Input.Waiting == 1);
    guest.Tell(RedirType.Reset);
    Check((await waitingRead.Answer).Header[1] == (byte)UsbStatus.Cancelled && await Eventually(() => disk.Resets == 1) && host.Presented, "a reset answers what is in flight as cancelled, reaches the device, and the device stays with the guest");
    Check((await Scsi(guest, [0x00, 0, 0, 0, 0, 0], 0)).Status == 0, "the stick works after the reset");
    waitingRead = guest.BeginIn(0x81, 512);
    await Eventually(() => disk.Input.Waiting == 1);
    disk.Unplug();
    var lost = await waitingRead.Answer;
    await guest.Event(RedirType.DeviceDisconnect);
    Check((UsbStatus)lost.Header[1] is UsbStatus.Cancelled or UsbStatus.IoError && !host.Presented, "a device that leaves: what is in flight is answered, then the guest is told it left");
    Check((await guest.Control(0x80, 6, 0x0100, 0, 18)).Status == UsbStatus.IoError && (await guest.BulkIn(0x81, 13)).Status == UsbStatus.IoError && (await guest.SetConfiguration(1)).Status == UsbStatus.IoError,
        "with no device, every request is answered as an error");
    var again = new SimDisk(Image(64), readOnly: true);
    await again.SetConfiguration(1, default);
    host.Attach(again);
    interfaces = await guest.Event(RedirType.InterfaceInfo);
    await guest.Event(RedirType.DeviceConnect);
    Check(Wire.U32(interfaces.Header, 0) == 1 && host.Presented, "another device attached on the same connection is shown to the guest: a device that comes back is followed");
    var modes = await Scsi(guest, [0x1a, 0, 0x3f, 0, 4, 0], 4);
    var refusedWrite = await Scsi(guest, Rw10(0x2a, 0, 1), 512, false, new byte[512]);
    Check(modes.Bytes[2] == 0x80 && refusedWrite.Status == 1, "a device in a configuration already is shown with it; this one is read-only and says so");
    // Several reads in flight on one endpoint, with transfers that finish in between: a finished one frees its
    // place in the host's table, and a later read can take it. QEMU ends (hw/usb/core.c, usb_packet_complete_one)
    // when an answer overtakes an older one on its endpoint, as it did in a test where an iPhone
    // with reads outstanding was taken away.
    var waitingReads = new List<(ulong Id, Task<RedirPacket> Answer)>();
    for (int i = 0; i < 6; i++)
    {
        waitingReads.Add(guest.BeginIn(0x81, 512));
        await Eventually(() => again.Input.Waiting == waitingReads.Count);
        await guest.Control(0x80, 6, 0x0100, 0, 18);
    }
    // The guest cancels every other read, and starts three more, which take the places the cancelled ones had.
    foreach (var r in waitingReads.Where((_, i) => i % 2 == 0).ToList())
    {
        guest.Tell(RedirType.CancelDataPacket, r.Id);
        await r.Answer;
        waitingReads.Remove(r);
    }
    await Eventually(() => again.Input.Waiting == waitingReads.Count);
    for (int i = 0; i < 3; i++)
    {
        waitingReads.Add(guest.BeginIn(0x81, 512));
        await Eventually(() => again.Input.Waiting == waitingReads.Count);
    }
    // Taken away by the host with its reads still waiting at the device, as the forwarder takes a device at its stop.
    host.Detach(again);
    foreach (var r in waitingReads) await r.Answer;
    await guest.Event(RedirType.DeviceDisconnect);
    var ids = waitingReads.Select(r => r.Id).ToList();
    Check(waitingReads.All(r => (UsbStatus)r.Answer.Result.Header[1] is UsbStatus.Cancelled or UsbStatus.IoError) && !host.Presented
        && guest.Log.Where(p => ids.Contains(p.Id)).Select(p => p.Id).SequenceEqual(ids),
        "a device taken away with reads waiting at it: they are answered in the order they were started, then the guest is told it left");
    host.Attach(again);
    await guest.Event(RedirType.InterfaceInfo);
    await guest.Event(RedirType.DeviceConnect);
    bool rejected = false;
    host.Rejected += () => rejected = true;
    guest.Tell(RedirType.FilterReject);
    Check(await Eventually(() => rejected) && !host.Presented, "QEMU refusing the device is reported");
    await guest.DisposeAsync();
    await run.WaitAsync(TimeSpan.FromSeconds(5));
    Check(run.IsCompletedSuccessfully, "the host ends when the connection closes");
    await link.DisposeAsync();
}

// ---- Interrupt endpoints, alternate settings, the control time limit ----
{
    var (guest, host, link, run) = await Session(controlTimeout: 200);
    var panel = new SimPanel();
    await panel.SetConfiguration(7, default);
    host.Attach(panel);
    var interfaces = await guest.Event(RedirType.InterfaceInfo);
    var eps = await guest.Event(RedirType.EpInfo);
    Check(Wire.U32(interfaces.Header, 0) == 2 && interfaces.Header[5] == 1 && interfaces.Header[37] == 0x0a && eps.Header[17] == 3 && eps.Header[1] == 3 && eps.Header[32 + 17] == 10 && Wire.U16(eps.Header, 96 + 34) == 8
        && eps.Header[18] == 255 && eps.Header[2] == 255, "two interfaces; the interrupt endpoints with interval and size; the second interface's first setting has no endpoint");
    var started = await guest.Ask(RedirType.StartInterruptReceiving, [SimPanel.ReportIn]);
    Check(started.Type == RedirType.InterruptReceivingStatus && started.Header[0] == 0 && started.Header[1] == SimPanel.ReportIn && await Eventually(() => panel.Reports.Waiting == 1), "interrupt receiving starts: the host reads the endpoint without being asked for each packet");
    panel.Reports.Send([1, 2, 3]); panel.Reports.Send([4, 5, 6, 7, 8, 9, 10, 11]); panel.Reports.Send([]);
    var r1 = await guest.Event(RedirType.InterruptPacket); var r2 = await guest.Event(RedirType.InterruptPacket); var r3 = await guest.Event(RedirType.InterruptPacket);
    Check(r1.Header.AsSpan().SequenceEqual<byte>([SimPanel.ReportIn, 0, 3, 0]) && r1.Data.AsSpan().SequenceEqual<byte>([1, 2, 3]) && r2.Data.Length == 8 && r2.Data[7] == 11 && r3.Data.Length == 0 && Wire.U16(r3.Header, 2) == 0,
        "each packet from the endpoint goes to the guest, in order, an empty one too");
    var stopped = await guest.Ask(RedirType.StopInterruptReceiving, [SimPanel.ReportIn]);
    Check(stopped.Header[0] == 0 && await Eventually(() => panel.Reports.Waiting == 0), "stopping aborts the host's read");
    panel.Reports.Send([9]);
    Check(await guest.Quiet(RedirType.InterruptPacket, 100), "and nothing more is sent");
    await guest.Ask(RedirType.StartInterruptReceiving, [SimPanel.ReportIn]);
    Check((await guest.Event(RedirType.InterruptPacket)).Data is [9], "started again, the packet that waited at the device arrives");
    panel.Reports.Stall();
    var stalled = await guest.Event(RedirType.InterruptReceivingStatus);
    Check(stalled.Header.AsSpan().SequenceEqual<byte>([(byte)UsbStatus.Stall, SimPanel.ReportIn]) && await Eventually(() => !panel.Reports.Halted && panel.Reports.Waiting == 0), "a halted interrupt endpoint: the guest is told, the halt is cleared, and the stream waits to be started again");
    var sentOut = await guest.Ask(RedirType.InterruptPacket, [SimPanel.ReportOut, 0, 3, 0], [7, 8, 9]);
    Check(sentOut.Header[1] == 0 && Wire.U16(sentOut.Header, 2) == 3 && panel.Written.Count == 1 && panel.Written[0].AsSpan().SequenceEqual<byte>([7, 8, 9]), "an interrupt transfer out reaches the device and is answered");
    Check((await guest.Ask(RedirType.InterruptPacket, [SimPanel.DataOut, 0, 1, 0], [1])).Header[1] == (byte)UsbStatus.Invalid, "an interrupt transfer on an endpoint that is none is refused");

    guest.Log.Clear();
    var alt = await guest.Ask(RedirType.SetAltSetting, [1, 1]);
    eps = guest.Log.Last(p => p.Type == RedirType.EpInfo);
    Check(alt.Type == RedirType.AltSettingStatus && alt.Header.AsSpan().SequenceEqual<byte>([0, 1, 1]) && panel.Settings.SequenceEqual([((byte)1, (byte)1)]) && eps.Header[18] == 2 && eps.Header[2] == 2 && eps.Header[64 + 18] == 1 && Wire.U16(eps.Header, 96 + 36) == 512 && eps.Header[17] == 3,
        "an alternate setting: asked of the device, and its endpoints appear beside the first interface's");
    Check((await guest.Ask(RedirType.GetAltSetting, [1])).Header.AsSpan().SequenceEqual<byte>([0, 1, 1]) && (await guest.Ask(RedirType.GetAltSetting, [0])).Header.AsSpan().SequenceEqual<byte>([0, 0, 0]), "the setting of an interface can be asked for");
    Check((await guest.Ask(RedirType.SetAltSetting, [5, 0])).Header.AsSpan().SequenceEqual<byte>([(byte)UsbStatus.Invalid, 5, 0xff]) && (await guest.Ask(RedirType.SetAltSetting, [1, 2])).Header.AsSpan().SequenceEqual<byte>([(byte)UsbStatus.Stall, 1, 1]),
        "an interface the device does not have is refused; a setting the device refuses leaves the one it has");
    panel.Data.Send([1, 2, 3, 4]);
    Check((await guest.BulkIn(SimPanel.DataIn, 512)).Data.Length == 4 && (await guest.BulkOut(SimPanel.DataOut, new byte[1000])).Length == 1000 && panel.Written[^1].Length == 1000, "the setting's bulk endpoints carry data, a short read with its own length");
    await guest.Ask(RedirType.StartInterruptReceiving, [SimPanel.ReportIn]);
    var dataRead = guest.BeginIn(SimPanel.DataIn, 512);
    await Eventually(() => panel.Data.Waiting == 1 && panel.Reports.Waiting == 1);
    alt = await guest.Ask(RedirType.SetAltSetting, [1, 0]);
    eps = guest.Log.Last(p => p.Type == RedirType.EpInfo);
    Check((await dataRead.Answer).Header[1] == (byte)UsbStatus.Cancelled && alt.Header.AsSpan().SequenceEqual<byte>([0, 1, 0]) && eps.Header[18] == 255 && eps.Header[2] == 255 && panel.Reports.Waiting == 1,
        "back to the first setting: the interface's transfer in flight is answered as cancelled and its endpoints are gone; the other interface's stream goes on");
    guest.Tell(RedirType.Reset);
    stalled = await guest.Event(RedirType.InterruptReceivingStatus);
    Check(stalled.Header[0] == (byte)UsbStatus.Stall && await Eventually(() => panel.Resets == 1 && panel.Reports.Waiting == 0), "a reset ends the receiving stream and tells the guest, whose driver starts it again");

    panel.Deaf = true;
    var watch = System.Diagnostics.Stopwatch.StartNew();
    var late = await guest.Control(0x80, 6, 0x0100, 0, 18);
    Check(late.Status == UsbStatus.Timeout && watch.ElapsedMilliseconds is >= 150 and < 3000, "a control transfer the device never answers ends at the time limit, as timed out");
    panel.Deaf = false;
    Check((await guest.Control(0x80, 6, 0x0100, 0, 18)).Status == UsbStatus.Success, "and the next one is carried out");
    await guest.DisposeAsync();
    await run.WaitAsync(TimeSpan.FromSeconds(5));
    await link.DisposeAsync();
}

// ---- A peer without the newer capabilities ----
{
    var (guest, host, link, run) = await Session(RedirCaps.ConnectDeviceVersion);
    var disk = new SimDisk(Image(64));
    await disk.SetConfiguration(1, default);
    host.Attach(disk);
    var eps = await guest.Event(RedirType.EpInfo);
    var connect = await guest.Event(RedirType.DeviceConnect);
    Check(eps.Header.Length == 96 && eps.Header[17] == 2 && connect.Header.Length == 10, "a peer without the newer capabilities is told the endpoints in the old layout");
    var inquiry = await Scsi(guest, [0x12, 0, 0, 0, 36, 0], 36);
    Check(inquiry.Bytes.Length == 36 && guest.BulkHeader(0x81, 1).Length == 8, "and bulk transfers work with 32-bit ids and 16-bit lengths");
    await guest.DisposeAsync();
    await run.WaitAsync(TimeSpan.FromSeconds(5));
    await link.DisposeAsync();
}

lock (hostLog) foreach (var line in hostLog) Console.WriteLine("  host: " + line);
DiskTargetTests.Run(Check);
await NbdTests.Run(Check);
if (args.Length == 1)
{
    await QemuRun.Boot(Path.GetFullPath(args[0]), Check);
    await NbdInterop.Run(Path.GetFullPath(args[0]), Check);
    await DiskQemuTests.Run(Path.GetFullPath(args[0]), Check);
}
Console.WriteLine($"{passed} USB checks passed.");
