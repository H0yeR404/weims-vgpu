// SPDX-License-Identifier: GPL-2.0-or-later
// The host against a real QEMU: its usb-redir device on an xHCI controller, and SeaBIOS as the only software in
// the machine. SeaBIOS finds the simulated stick, reads its boot block and runs it; the boot block reads one
// block, writes it to another and makes QEMU exit. That takes control transfers, bulk transfers in both
// directions and the firmware's whole enumeration through libusbredirparser, which the tests above cannot.
using System.Diagnostics;
using System.Net.Sockets;
using Weims.Core;
using Weims.Usb.Redir;

static class QemuRun
{
    // 16-bit code at 0000:7C00. Reads block 1 to 0000:7E00, writes it to block 2, then writes 0x2A to port 0xF4,
    // or 0x15 where the BIOS reports an error: isa-debug-exit ends QEMU with (value << 1) | 1.
    static readonly byte[] BootBlock =
    [
        0x31, 0xc0, 0x8e, 0xd8, 0x8e, 0xc0, 0x8e, 0xd0, 0xbc, 0x00, 0x7c, 0xbb, 0x00, 0x7e,
        0xb8, 0x01, 0x02, 0xb9, 0x02, 0x00, 0xb6, 0x00, 0xcd, 0x13, 0x72, 0x13,
        0xb8, 0x01, 0x03, 0xb9, 0x03, 0x00, 0xb6, 0x00, 0xcd, 0x13, 0x72, 0x07,
        0xb0, 0x2a, 0xe6, 0xf4, 0xf4, 0xeb, 0xfd,
        0xb0, 0x15, 0xe6, 0xf4, 0xf4, 0xeb, 0xfd
    ];
    const int Booted = (0x2a << 1) | 1;

    public static async Task Boot(string runtime, Action<bool, string> Check)
    {
        string qemu = Path.Combine(runtime, "qemu-system-x86_64.exe"), bios = Path.Combine(runtime, "pc-bios");
        if (!File.Exists(qemu) || !Directory.Exists(bios)) throw new ArgumentException("Not a runtime folder: " + runtime);
        var bytes = new byte[2048 * SimDisk.Block];
        BootBlock.CopyTo(bytes, 0); bytes[510] = 0x55; bytes[511] = 0xaa;
        for (int i = 0; i < SimDisk.Block; i++) bytes[SimDisk.Block + i] = (byte)(i * 3 + 1);
        var image = new MemoryStream();
        image.Write(bytes);
        var disk = new SimDisk(image);
        // As a device comes from Windows: in its first configuration.
        await disk.SetConfiguration(1, default);

        string name = "weims-usb-test-" + Guid.NewGuid().ToString("N");
        string socket = QmpEndpoint.PathFor(name + "-usb0");
        QmpEndpoint.Prepare(socket, null);
        string firmwareLog = Path.Combine(Path.GetTempPath(), name + "-seabios.log");
        var info = new ProcessStartInfo(qemu) { UseShellExecute = false, CreateNoWindow = true };
        // A machine with nothing but the controller and the redirected port. Where the stick is not there yet when
        // SeaBIOS looks, it finds nothing to boot and starts over after a second.
        foreach (var a in new[] {
            "-machine", "q35,accel=tcg", "-m", "64M", "-L", bios, "-nodefaults", "-display", "none", "-name", name, "-boot", "reboot-timeout=1000",
            "-device", "qemu-xhci,id=xhci", "-chardev", $"socket,id=usbr0,path={LaunchPlan.Q(socket)},server=on,wait=off",
            "-device", "usb-redir,id=usbd0,chardev=usbr0,bus=xhci.0", "-device", "isa-debug-exit,iobase=0xf4,iosize=0x04",
            "-chardev", $"file,id=firmware,path={LaunchPlan.Q(firmwareLog)}", "-device", "isa-debugcon,iobase=0x402,chardev=firmware" })
            info.ArgumentList.Add(a);
        using var process = Process.Start(info) ?? throw new IOException("QEMU did not start.");
        var hostLog = new List<string>();
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            for (int i = 0; ; i++)
            {
                try { await client.ConnectAsync(new UnixDomainSocketEndPoint(socket), limit.Token); break; }
                catch (SocketException) when (i < 500 && !process.HasExited) { await Task.Delay(20, limit.Token); }
            }
            await using var link = await RedirLink.Open(new NetworkStream(client, ownsSocket: true), "Weims USB test", limit.Token);
            Check(link.PeerVersion.StartsWith("qemu usb-redir guest") && link.Peer == Guest.Qemu,
                $"QEMU's usb-redir device answers the hello with the capabilities the tests above assume of it ({link.PeerVersion}, {(uint)link.Peer:x})");
            var host = new RedirHost(link, m => { lock (hostLog) hostLog.Add(m); });
            bool rejected = false;
            host.Rejected += () => rejected = true;
            var run = host.Run(limit.Token);
            host.Attach(disk);
            await process.WaitForExitAsync(limit.Token);
            Check(!rejected, "QEMU takes the device it is shown");
            Check(process.ExitCode == Booted, $"SeaBIOS boots from the stick behind usb-redir and the boot block's read and write succeed (QEMU's exit code {process.ExitCode}, expected {Booted}; SeaBIOS's log: {firmwareLog})");
            var buffer = image.GetBuffer();
            Check(buffer.AsSpan(2 * SimDisk.Block, SimDisk.Block).SequenceEqual(buffer.AsSpan(SimDisk.Block, SimDisk.Block)), "the block the boot code wrote arrived on the stick byte for byte: bulk out through QEMU");
            Check(disk.Commands.Contains(0x12) && disk.Commands.Contains(0x25) && disk.Commands.Contains(0x28) && disk.Commands.Contains(0x2a),
                "the stick saw the firmware's commands: " + string.Join(' ', disk.Commands.Distinct().Select(c => c.ToString("x2"))));
            try { await run.WaitAsync(TimeSpan.FromSeconds(5)); } catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or TimeoutException) { }
            Check(run.IsCompleted, "the host ends when QEMU does");
        }
        finally
        {
            if (!process.HasExited) { try { process.Kill(); process.WaitForExit(5000); } catch (Exception) { } }
            lock (hostLog) foreach (var line in hostLog) Console.WriteLine("  host: " + line);
            QmpEndpoint.Prepare(socket, socket);
        }
    }
}
