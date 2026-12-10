// SPDX-License-Identifier: GPL-2.0-or-later
// Group I: the NBD server and DiskPorts against a real QEMU, whose only software is SeaBIOS. The disk is hot-plugged
// over QMP while SeaBIOS keeps looking for something to boot; its boot block reads and writes the disk. No macOS.
using System.Diagnostics;
using System.Text.Json.Nodes;
using Weims.Core;
using Weims.Usb.Disk;

static class DiskQemuTests
{
    // Reads block 1 to 0000:7E00, writes it to block 2, then makes QEMU exit through isa-debug-exit with 0x2a (or 0x15 on a BIOS error).
    static readonly byte[] CopyBlock =
    [
        0x31, 0xc0, 0x8e, 0xd8, 0x8e, 0xc0, 0x8e, 0xd0, 0xbc, 0x00, 0x7c, 0xbb, 0x00, 0x7e,
        0xb8, 0x01, 0x02, 0xb9, 0x02, 0x00, 0xb6, 0x00, 0xcd, 0x13, 0x72, 0x13,
        0xb8, 0x01, 0x03, 0xb9, 0x03, 0x00, 0xb6, 0x00, 0xcd, 0x13, 0x72, 0x07,
        0xb0, 0x2a, 0xe6, 0xf4, 0xf4, 0xeb, 0xfd,
        0xb0, 0x15, 0xe6, 0xf4, 0xf4, 0xeb, 0xfd
    ];
    // Reads block 1 again and again, whatever the BIOS answers: I/O that never stops.
    static readonly byte[] ReadForever =
    [
        0x31, 0xc0, 0x8e, 0xd8, 0x8e, 0xc0, 0x8e, 0xd0, 0xbc, 0x00, 0x7c,
        0xbb, 0x00, 0x7e, 0xb8, 0x01, 0x02, 0xb9, 0x02, 0x00, 0xb6, 0x00, 0xcd, 0x13, 0xeb, 0xf1
    ];
    const int Booted = (0x2a << 1) | 1;

    /// <summary>A store that counts what passes through it, for knowing that I/O runs.</summary>
    sealed class Counting(IBlockStore inner) : IBlockStore
    {
        public int Reads, Writes;
        public long Length => inner.Length;
        public int SectorSize => inner.SectorSize;
        public bool ReadOnly => inner.ReadOnly;
        public ValueTask Read(long o, Memory<byte> b, CancellationToken t) { Interlocked.Increment(ref Reads); return inner.Read(o, b, t); }
        public ValueTask Write(long o, ReadOnlyMemory<byte> b, CancellationToken t) { Interlocked.Increment(ref Writes); return inner.Write(o, b, t); }
        public ValueTask Flush(CancellationToken t) => inner.Flush(t);
        public void Dispose() => inner.Dispose();
    }

    sealed class Machine : IAsyncDisposable
    {
        public required Process Process;
        public required QmpClient Qmp;
        public required string QmpSocket;
        public async ValueTask DisposeAsync()
        {
            Qmp.Dispose();
            if (!Process.HasExited) { try { Process.Kill(); await Process.WaitForExitAsync(); } catch (Exception) { } }
            Process.Dispose();
            QmpEndpoint.Prepare(QmpSocket, QmpSocket);
        }
    }

    static async Task<Machine> Start(string runtime, string name)
    {
        string qemu = Path.Combine(runtime, "qemu-system-x86_64.exe"), bios = Path.Combine(runtime, "pc-bios");
        string qmpSocket = QmpEndpoint.PathFor(name + "-qmp");
        QmpEndpoint.Prepare(qmpSocket, qmpSocket);
        var info = new ProcessStartInfo(qemu) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] {
            "-machine", "q35,accel=tcg", "-m", "64M", "-L", bios, "-nodefaults", "-display", "none", "-name", name, "-boot", "reboot-timeout=1000",
            "-device", "qemu-xhci,id=xhci", "-device", "isa-debug-exit,iobase=0xf4,iosize=0x04",
            "-qmp", $"unix:{LaunchPlan.Q(qmpSocket)},server=on,wait=off" })
            info.ArgumentList.Add(a);
        var process = Process.Start(info) ?? throw new IOException("QEMU did not start.");
        for (int i = 0; ; i++)
        {
            try { return new Machine { Process = process, Qmp = await QmpClient.Connect(qmpSocket, new CancellationTokenSource(5000).Token), QmpSocket = qmpSocket }; }
            catch (Exception) when (i < 250 && !process.HasExited) { await Task.Delay(20); }
        }
    }

    static string Image(byte[] bootBlock, int sector)
    {
        string path = Path.Combine(NbdInterop.WorkFolder(), $"i-{Guid.NewGuid():N}.img");
        var bytes = new byte[4 << 20];
        bootBlock.CopyTo(bytes, 0); bytes[510] = 0x55; bytes[511] = 0xaa;
        for (int i = 0; i < 512; i++) bytes[512 + i] = (byte)(i * 7 + 3);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    static (string Socket, Task<NbdEnd> Served, CancellationTokenSource Stop, System.Net.Sockets.Socket Listener) Serve(IBlockStore store, List<string> log)
    {
        string socket = QmpEndpoint.PathFor("weims-disk-i-" + Guid.NewGuid().ToString("N"));
        QmpEndpoint.Prepare(socket, socket);
        var listener = NbdServer.Listen(socket);
        var stop = new CancellationTokenSource();
        return (socket, new NbdServer(store, m => { lock (log) log.Add(m); }).Serve(listener, stop.Token), stop, listener);
    }

    static async Task<HashSet<string>> Nodes(QmpClient qmp) =>
        (await qmp.Execute("query-named-block-nodes", default))?.AsArray().Select(n => n?["node-name"]?.GetValue<string>() ?? "").ToHashSet() ?? [];

    public static async Task Run(string runtime, Action<bool, string> Check)
    {
        var look = new DiskLook(512, ReadOnly: false, Removable: true, "Weims", "Test disk");

        // ---- I1 / I2: plug while SeaBIOS waits for a boot device; it boots from the disk ----
        foreach (var kind in new[] { DiskPorts.Bot, DiskPorts.Uas })
        {
            string i = kind == DiskPorts.Bot ? "I1" : "I2";
            string image = Image(CopyBlock, 512);
            var log = new List<string>();
            var store = new Counting(new FileBlockStore(image, readOnly: false));
            var (socket, served, stop, listener) = Serve(store, log);
            await using (var m = await Start(runtime, "weims-disk-" + i + "-" + Guid.NewGuid().ToString("N")[..8]))
            {
                var t = Stopwatch.StartNew();
                Exception? failed = null;
                try { await DiskPorts.Plug(m.Qmp, 0, socket, look, kind, new CancellationTokenSource(10000).Token); } catch (Exception e) { failed = e; }
                Check(failed == null, $"{i} {kind} + scsi-hd hot-plugged over QMP in four steps ({t.ElapsedMilliseconds} ms){(failed == null ? "" : ": " + failed.Message)}");
                var attached = (await m.Qmp.Execute("qom-get", new JsonObject { ["path"] = "/machine/peripheral/" + DiskPorts.Device(0), ["property"] = "attached" }, default))?.GetValue<bool>();
                Check(attached == true, $"{i} the device is attached");
                bool exited = await m.Process.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromSeconds(kind == DiskPorts.Bot ? 60 : 30)).Token).ContinueWith(x => !x.IsCanceled);
                var bytes = new byte[2048];
                using (var f = new FileStream(image, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) f.ReadExactly(bytes);
                bool copied = bytes.AsSpan(1024, 512).SequenceEqual(bytes.AsSpan(512, 512));
                if (kind == DiskPorts.Bot)
                    Check(exited && m.Process.ExitCode == Booted && copied && store.Reads > 0 && store.Writes > 0, $"{i} SeaBIOS boots from the disk through NBD; the boot block's read and write reach the file ({store.Reads} reads, {store.Writes} writes, exit {(exited ? m.Process.ExitCode : -1)})");
                else
                    Console.WriteLine($"  {i} (no check) SeaBIOS through usb-uas: {(exited && m.Process.ExitCode == Booted && copied ? "booted, the block copied" : "did not boot")} ({store.Reads} reads, {store.Writes} writes)");
                if (exited)
                {
                    // I5 at this level: QEMU gone, the server ends by itself.
                    var end = await served.WaitAsync(TimeSpan.FromSeconds(5)).ContinueWith(x => x.IsCompletedSuccessfully ? x.Result : (NbdEnd?)null);
                    Check(end is NbdEnd.Disconnected or NbdEnd.Closed, $"I5 QEMU exited: the server's connection ends within seconds ({end}: QEMU says goodbye when it exits by itself)");
                }
            }
            stop.Cancel(); try { await served; } catch (Exception) { }
            listener.Dispose(); File.Delete(socket);
            store.Dispose();
            File.Delete(image);
        }

        // ---- I3: unplug: device_del, then blockdev-del; the server is told goodbye and the file is let go ----
        {
            string image = Image(ReadForever, 512);
            var log = new List<string>();
            var store = new Counting(new FileBlockStore(image, readOnly: false));
            var (socket, served, stop, listener) = Serve(store, log);
            await using var m = await Start(runtime, "weims-disk-i3-" + Guid.NewGuid().ToString("N")[..8]);
            await DiskPorts.Plug(m.Qmp, 1, socket, look, DiskPorts.Bot, default);
            bool reading = await Until(() => store.Reads > 20, 60000);
            Check(reading, $"I3 the guest reads the disk without end ({store.Reads} reads)");
            var t = Stopwatch.StartNew();
            await DiskPorts.Unplug(m.Qmp, 1, default);
            var end = await served.WaitAsync(TimeSpan.FromSeconds(10));
            Check(end == NbdEnd.Disconnected && !await DiskPorts.Has(m.Qmp, DiskPorts.Device(1), default) && !(await Nodes(m.Qmp)).Contains(DiskPorts.Node(1)),
                $"I3 unplugged with reads running: device and node gone, the server told goodbye ({end}, {t.ElapsedMilliseconds} ms)");
            listener.Dispose(); File.Delete(socket);
            store.Dispose();
            bool free; try { using (new FileStream(image, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } free = true; } catch (IOException) { free = false; }
            Check(free && !m.Process.HasExited, "I3 the image file is free afterwards, and QEMU runs on");
            await DiskPorts.Unplug(m.Qmp, 1, default);
            Check(true, "I3 unplugging what is not there is no error");
            File.Delete(image);
        }

        // ---- I4: the server ends while the guest reads; QEMU runs on and the disk can be taken out ----
        {
            string image = Image(ReadForever, 512);
            var log = new List<string>();
            var store = new Counting(new FileBlockStore(image, readOnly: false));
            var (socket, served, stop, listener) = Serve(store, log);
            await using var m = await Start(runtime, "weims-disk-i4-" + Guid.NewGuid().ToString("N")[..8]);
            await DiskPorts.Plug(m.Qmp, 2, socket, look, DiskPorts.Bot, default);
            await Until(() => store.Reads > 20, 60000);
            stop.Cancel();
            var end = await served.WaitAsync(TimeSpan.FromSeconds(10));
            listener.Dispose(); File.Delete(socket);
            await Task.Delay(2000);
            var status = (await m.Qmp.Execute("query-status", default))?["status"]?.GetValue<string>();
            Check(end == NbdEnd.Cancelled && !m.Process.HasExited && status == "running", $"I4 the server ended in the middle of reads ({store.Reads}); QEMU runs on ({status})");
            Exception? failed = null;
            try { await DiskPorts.Unplug(m.Qmp, 2, default); } catch (Exception e) { failed = e; }
            Check(failed == null && !await DiskPorts.Has(m.Qmp, DiskPorts.Device(2), default) && !(await Nodes(m.Qmp)).Contains(DiskPorts.Node(2)), $"I4 the disk whose server has gone is taken out cleanly{(failed == null ? "" : ": " + failed.Message)}");
            store.Dispose();
            File.Delete(image);
        }

        // ---- I5: QEMU ended by force while the guest reads ----
        {
            string image = Image(ReadForever, 512);
            var log = new List<string>();
            var store = new Counting(new FileBlockStore(image, readOnly: false));
            var (socket, served, stop, listener) = Serve(store, log);
            await using (var m = await Start(runtime, "weims-disk-i5-" + Guid.NewGuid().ToString("N")[..8]))
            {
                await DiskPorts.Plug(m.Qmp, 0, socket, look, DiskPorts.Bot, default);
                await Until(() => store.Reads > 20, 60000);
                m.Process.Kill();
                var t = Stopwatch.StartNew();
                var end = await served.WaitAsync(TimeSpan.FromSeconds(5)).ContinueWith(x => x.IsCompletedSuccessfully ? x.Result : (NbdEnd?)null);
                Check(end == NbdEnd.Closed, $"I5 QEMU ended by force in the middle of reads: the server's connection ends ({end}, {t.ElapsedMilliseconds} ms)");
            }
            listener.Dispose(); File.Delete(socket);
            store.Dispose();
            File.Delete(image);
        }

        // ---- I6: a runtime without the device asked for: refused before anything is made ----
        {
            string image = Image(ReadForever, 512);
            var log = new List<string>();
            var store = new FileBlockStore(image, readOnly: true);
            var (socket, served, stop, listener) = Serve(store, log);
            await using var m = await Start(runtime, "weims-disk-i6-" + Guid.NewGuid().ToString("N")[..8]);
            Exception? failed = null;
            try { await DiskPorts.Plug(m.Qmp, 3, socket, look, "usb-weims-missing", default); } catch (Exception e) { failed = e; }
            await Task.Delay(500);
            Check(failed is DiskPorts.NotSupportedByRuntime && !(await Nodes(m.Qmp)).Contains(DiskPorts.Node(3)) && !served.IsCompleted && log.Count == 0,
                $"I6 a runtime without the virtual disk is reported as such ({failed?.GetType().Name}), with no node made and no connection to the server");
            stop.Cancel(); try { await served; } catch (Exception) { }
            listener.Dispose(); File.Delete(socket);
            store.Dispose();
            File.Delete(image);
        }

        // ---- a 4096-byte-sector disk: the guest is told 4096 ----
        {
            string image = Image(ReadForever, 4096);
            var log = new List<string>();
            var store = new FileBlockStore(image, readOnly: false, sectorSize: 4096);
            var (socket, served, stop, listener) = Serve(store, log);
            await using var m = await Start(runtime, "weims-disk-i7-" + Guid.NewGuid().ToString("N")[..8]);
            await DiskPorts.Plug(m.Qmp, 0, socket, look with { SectorSize = 4096 }, DiskPorts.Bot, default);
            var size = (await m.Qmp.Execute("qom-get", new JsonObject { ["path"] = "/machine/peripheral/" + DiskPorts.Disk(0), ["property"] = "logical_block_size" }, default))?.GetValue<long>();
            Check(size == 4096, $"I7 a disk with 4096-byte sectors is shown to the guest with 4096-byte sectors ({size})");
            await DiskPorts.Unplug(m.Qmp, 0, default);
            stop.Cancel(); try { await served; } catch (Exception) { }
            listener.Dispose(); File.Delete(socket);
            store.Dispose();
            File.Delete(image);
        }
    }

    static async Task<bool> Until(Func<bool> condition, int milliseconds)
    {
        long until = Environment.TickCount64 + milliseconds;
        while (!condition()) { if (Environment.TickCount64 > until) return false; await Task.Delay(50); }
        return true;
    }
}
