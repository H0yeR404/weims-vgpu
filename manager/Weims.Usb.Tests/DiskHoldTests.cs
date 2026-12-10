// SPDX-License-Identifier: GPL-2.0-or-later
// Group K: making Windows let go of a disk and having it back, on a VHD file this run makes, attaches, and detaches
// and deletes at the end. Needs an administrator. Before anything is held the disk is checked to be that VHD (a
// "Msft Virtual Disk" of the size made, on the file-backed bus), so no other disk is ever touched.
// The test calls the classes directly; the helper's own command (disk-serve) has no way in for tests.
using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using Weims.Core;
using Weims.Usb.Disk;
using Weims.Usb.Driver;

static class DiskHoldTests
{
    const long VhdMiB = 256;
    const int FileBytes = 8 << 20;

    public static async Task<int> Run(string work, string? runtime)
    {
        Directory.CreateDirectory(work);
        var logPath = Path.Combine(work, "k-run.log");
        using var logFile = new StreamWriter(logPath, append: false) { AutoFlush = true };
        int passed = 0, failed = 0;
        void Log(string m) { var line = $"{DateTime.Now:HH:mm:ss.fff} {m}"; Console.WriteLine(line); lock (logFile) logFile.WriteLine(line); }
        void Check(bool ok, string name) { Log((ok ? "PASS " : "FAIL ") + name); if (ok) passed++; else failed++; }
        if (!DriverSession.Elevated()) { Log("needs an administrator"); return 3; }
        string vhd = Path.Combine(work, "k.vhdx");
        try
        {
            if (File.Exists(vhd)) Diskpart(work, $"select vdisk file=\"{vhd}\"\ndetach vdisk", Log);
            File.Delete(vhd);
            var before = DiskTarget.Read().Disks.Select(d => d.Number).ToHashSet();
            Diskpart(work, $"create vdisk file=\"{vhd}\" maximum={VhdMiB} type=expandable\nselect vdisk file=\"{vhd}\"\nattach vdisk\nconvert gpt\ncreate partition primary\nformat fs=ntfs quick label=WEIMSK\nassign", Log);
            DiskEntry? disk = null;
            for (int i = 0; i < 40 && disk == null; i++) { disk = DiskTarget.Read().Disks.FirstOrDefault(d => !before.Contains(d.Number)); if (disk == null) await Task.Delay(250); }
            // The one safety check everything below rests on.
            if (disk == null || disk.Product != "Virtual Disk" || disk.Size != VhdMiB << 20 || disk.BusType != 15)
            { Log($"the new disk is not the VHD made ({disk?.Number}, '{disk?.Product}', {disk?.Size}, bus {disk?.BusType}); stopping"); return 1; }
            int n = disk.Number;
            Log($"VHD attached as disk {n}, {disk.SectorSize}-byte sectors, removable media {disk.RemovableMedia}");
            string root = await Root(n) ?? throw new IOException("the VHD's volume has no drive letter");
            string file = Path.Combine(root, "k1.bin");
            var content = RandomNumberGenerator.GetBytes(FileBytes);
            await File.WriteAllBytesAsync(file, content);
            string hash = Convert.ToHexString(SHA256.HashData(content));
            Log($"volume {root} with {file}");

            // ---- K2: a file open on the volume: refused, nothing changed ----
            using (var open = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var t = Stopwatch.StartNew();
                Exception? thrown = null;
                try { using var h = DiskHold.Take(n, Volumes(n), offline: false, Log); } catch (Exception e) { thrown = e; }
                Check(thrown is DiskInUseException, $"K2 with a file open on the volume the hold is refused as in use ({thrown?.GetType().Name}: {thrown?.Message}; {t.ElapsedMilliseconds} ms)");
                Check(Accessible(root) && Hash(file) == hash && !DiskHold.IsOffline(n), "K2 nothing changed: the volume is mounted, the file is the same, the disk online");
            }

            // ---- K1 (lock) and K3 (offline): let go, the whole disk read and written, back ----
            foreach (bool offline in new[] { false, true })
            {
                string k = offline ? "K3" : "K1";
                // Where the volume lies is read before: an offline disk has no volume to ask.
                var (start, length) = Extent(n, root);
                using (var hold = DiskHold.Take(n, Volumes(n), offline, Log))
                {
                    Check(!Accessible(root), $"{k} held{(offline ? " offline" : " by lock and dismount")}: the volume {root} is not reachable");
                    if (offline) Check(DiskHold.IsOffline(n) && hold.TookOffline, "K3 the disk is offline");
                    using var store = new PhysicalDisk(n, readOnly: false);
                    var t = Stopwatch.StartNew();
                    string whole = await HashDisk(store);
                    Log($"{k} the whole disk read in {t.ElapsedMilliseconds} ms ({store.Length / Math.Max(1, t.ElapsedMilliseconds) * 1000 >> 20} MiB/s), {store.SectorSize}-byte sectors");
                    Check(store.Length == VhdMiB << 20, $"{k} the disk's size through the store is the VHD's");
                    bool inside = await RoundTrip(store, start + length / 2 / (1 << 20) * (1 << 20), 1 << 20);
                    bool atEnd = await RoundTrip(store, store.Length - 4096, 4096);
                    Check(inside && atEnd, $"{k} writes inside the volume's sectors and at the disk's end land and read back, and the old bytes are put back");
                    Check(await HashDisk(store) == whole, $"{k} afterwards the whole disk is as it was");
                }
                Check(await Eventually(() => Accessible(root)) && Hash(file) == hash && !DiskHold.IsOffline(n), $"{k} let go: the volume is back with the file unchanged, the disk online");
                var scan = ScanVolume(root);
                Check(scan.Contains("NoErrorsFound"), $"{k} the file system check (Repair-Volume -Scan, read-only) finds no problem ({scan})");
            }

            // ---- K4: the guest repartitions while the disk is held ----
            foreach (bool offline in new[] { false, true })
            {
                string mode = offline ? "offline" : "lock";
                var (start, length) = Extent(n, root);
                byte[] head, tail;
                using (var hold = DiskHold.Take(n, Volumes(n), offline, Log))
                using (var store = new PhysicalDisk(n, readOnly: false))
                {
                    head = await ReadAt(store, 0, 34 * 512);
                    tail = await ReadAt(store, store.Length - 33 * 512, 33 * 512);
                    // An MBR with one NTFS partition where the GPT partition was, GPT headers wiped: a layout Windows would mount at once if it looked.
                    var mbr = new byte[34 * 512];
                    BitConverter.GetBytes(0x5745494Du).CopyTo(mbr, 440);
                    mbr[446 + 4] = 0x07;
                    mbr[446 + 1] = 0xfe; mbr[446 + 2] = 0xff; mbr[446 + 3] = 0xff; mbr[446 + 5] = 0xfe; mbr[446 + 6] = 0xff; mbr[446 + 7] = 0xff;
                    BitConverter.GetBytes((uint)(start / 512)).CopyTo(mbr, 446 + 8);
                    BitConverter.GetBytes((uint)(length / 512)).CopyTo(mbr, 446 + 12);
                    mbr[510] = 0x55; mbr[511] = 0xaa;
                    await WriteAt(store, 0, mbr);
                    await WriteAt(store, store.Length - 33 * 512, new byte[33 * 512]);
                    await FileBlockStoreFlush(store);
                    await Task.Delay(5000);
                    var reachable = DiskTarget.Read().Volumes.Where(v => v.Disks.Contains(n)).SelectMany(v => v.Paths).Where(Accessible).ToList();
                    Check(reachable.Count == 0, $"K4 ({mode}) 5 s after the partition table was rewritten under the hold Windows has mounted nothing of the disk ({string.Join(' ', reachable)})");
                }
                bool seen = await Eventually(() => Style(n) == 0 && DiskTarget.Read().Volumes.Where(v => v.Disks.Contains(n)).SelectMany(v => v.Paths).Any(p => File.Exists(Path.Combine(p, "k1.bin")) && Hash(Path.Combine(p, "k1.bin")) == hash), 15000);
                Check(seen, $"K4 ({mode}) let go: Windows reads the new table (MBR now) and mounts its partition, the file on it unchanged");
                // Back to the VHD's own table.
                using (var hold = DiskHold.Take(n, Volumes(n), offline: false, Log))
                using (var store = new PhysicalDisk(n, readOnly: false))
                {
                    await WriteAt(store, 0, head);
                    await WriteAt(store, store.Length - 33 * 512, tail);
                    await FileBlockStoreFlush(store);
                }
                bool back = await Eventually(() => Style(n) == 1 && Volumes(n).SelectMany(v => v.Paths).Any(p => p.Length == 3 && Hash(Path.Combine(p, "k1.bin")) == hash), 15000);
                // The volume may come back under another letter; the tests after this one use where it is now.
                root = await Root(n) ?? root;
                file = Path.Combine(root, "k1.bin");
                Check(back, $"K4 ({mode}) the GPT table put back: the volume is back ({root}) with the file");
            }

            // ---- K5: the helper is ended by force while it holds the disk ----
            foreach (bool offline in new[] { false, true })
            {
                string mode = offline ? "offline" : "lock";
                string journalPath = Path.Combine(work, $"k5-{mode}.json");
                File.Delete(journalPath);
                var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
                foreach (var a in new[] { "disk-k-child", n.ToString(), mode, journalPath, disk.Instance }) info.ArgumentList.Add(a);
                using var child = Process.Start(info)!;
                string? line = await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30));
                Check(line == "held" && !Accessible(root), $"K5 ({mode}) a helper process holds the disk ({line})");
                child.Kill();
                await child.WaitForExitAsync();
                if (!offline)
                {
                    Check(await Eventually(() => Accessible(root) && Hash(file) == hash, 10000), "K5 (lock) the helper ended by force: the volume comes back by itself, the file unchanged");
                }
                else
                {
                    await Task.Delay(2000);
                    Check(DiskHold.IsOffline(n) && !Accessible(root), "K5 (offline) the helper ended by force: the disk stays offline");
                    var journal = JsonSerializer.Deserialize<HelperJournal>(File.ReadAllText(journalPath))!;
                    Check(journal.OfflineDisk == n && journal.DiskInstance == disk.Instance, "K5 (offline) the journal written before going offline names the disk");
                    bool recovered = DiskServeSession.Recover(journal, Log);
                    Check(recovered && journal.OfflineDisk == -1 && !DiskHold.IsOffline(n) && await Eventually(() => Accessible(root) && Hash(file) == hash, 10000), "K5 (offline) the repair brings the disk online and the volume back, the file unchanged");
                }
            }

            // ---- Q5 with an administrator's socket: in the helper's own folder, only this user allowed to connect ----
            if (runtime != null)
            {
                HelperStore.Ensure();
                string socket = Path.Combine(HelperStore.Folder, "nbd-k-test.sock");
                File.Delete(socket);
                string image = Path.Combine(work, "q5.img");
                await File.WriteAllBytesAsync(image, new byte[4 << 20]);
                using var store = new FileBlockStore(image, readOnly: true);
                using var listener = NbdServer.Listen(socket);
                DiskServeSession.AllowOnly(socket, WindowsIdentity.GetCurrent().User!);
                var serving = new NbdServer(store, m => Log("q5 nbd: " + m)).Serve(listener, new CancellationTokenSource(TimeSpan.FromSeconds(120)).Token);
                File.WriteAllText(Path.Combine(work, "q5-ready"), socket);
                Log($"Q5 an administrator's socket waits at {socket} for 120 s; a client without rights is to connect");
                var end = await serving;
                listener.Dispose();
                File.Delete(socket);
                File.Delete(Path.Combine(work, "q5-ready"));
                Check(end == NbdEnd.Disconnected, $"Q5 a client without an administrator's rights connected to the administrator's socket in the helper's folder and said goodbye ({end})");
            }
        }
        catch (Exception e) { Log("ERROR " + e); failed++; }
        finally
        {
            try { Diskpart(work, $"select vdisk file=\"{vhd}\"\ndetach vdisk", Log); File.Delete(vhd); Log("VHD detached and deleted"); }
            catch (Exception e) { Log("the VHD was not cleaned up: " + e.Message); }
            Log($"{passed} passed, {failed} failed");
        }
        return failed == 0 ? 0 : 1;
    }

    /// <summary>The child of K5: holds the disk and waits to be killed.</summary>
    public static int Child(int n, string mode, string journalPath, string instance)
    {
        var hold = DiskHold.Take(n, Volumes(n), mode == "offline", _ => { },
            () => File.WriteAllText(journalPath, JsonSerializer.Serialize(new HelperJournal { Device = "test", DiskInstance = instance, OfflineDisk = n, HelperPid = Environment.ProcessId })));
        Console.WriteLine("held");
        Thread.Sleep(Timeout.Infinite);
        GC.KeepAlive(hold);
        return 0;
    }

    static IReadOnlyList<VolumeEntry> Volumes(int n) => DiskTarget.Read().Volumes.Where(v => v.Disks.Contains(n)).ToList();

    static async Task<string?> Root(int n)
    {
        for (int i = 0; i < 40; i++)
        {
            if (Volumes(n).SelectMany(v => v.Paths).FirstOrDefault(p => p.Length == 3) is { } root) return root;
            await Task.Delay(250);
        }
        return null;
    }

    static (long Start, long Length) Extent(int n, string root)
    {
        var name = DiskIo.VolumeOf(root) ?? throw new IOException("no volume at " + root);
        using var v = DiskIo.Open(name.TrimEnd('\\'), read: false, write: false);
        var e = DiskIo.VolumeExtents(v).Single(x => x.Disk == n);
        return (e.Start, e.Length);
    }

    /// <summary>The disk's partition style: 0 MBR, 1 GPT, 2 raw; -1 when unreadable.</summary>
    static int Style(int n)
    {
        try { using var h = DiskIo.Open($@"\\.\PhysicalDrive{n}", read: true, write: false); return BitConverter.ToInt32(DiskIo.Control(h, DiskIo.DiskGetDriveLayoutEx, null, 48 + 144 * 130, "layout"), 0); }
        catch (IOException) { return -1; }
    }

    static bool Accessible(string root) { try { Directory.GetFiles(root); return true; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } }
    static string Hash(string path) { try { using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); return Convert.ToHexString(SHA256.HashData(f)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; } }

    static async Task<bool> Eventually(Func<bool> condition, int milliseconds = 10000)
    {
        long until = Environment.TickCount64 + milliseconds;
        while (true) { if (condition()) return true; if (Environment.TickCount64 > until) return false; await Task.Delay(250); }
    }

    static async Task<string> HashDisk(IBlockStore store)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var buffer = new AlignedBuffer(1 << 20);
        for (long at = 0; at < store.Length; at += 1 << 20)
        {
            await store.Read(at, buffer.Memory, default);
            sha.AppendData(buffer.GetSpan());
        }
        return Convert.ToHexString(sha.GetHashAndReset());
    }

    static async Task<byte[]> ReadAt(IBlockStore store, long offset, int length)
    {
        using var buffer = new AlignedBuffer(length);
        await store.Read(offset, buffer.Memory, default);
        return buffer.GetSpan().ToArray();
    }

    static async Task WriteAt(IBlockStore store, long offset, byte[] data)
    {
        using var buffer = new AlignedBuffer(data.Length);
        data.CopyTo(buffer.GetSpan());
        await store.Write(offset, buffer.Memory, default);
    }

    static ValueTask FileBlockStoreFlush(IBlockStore store) => store.Flush(default);

    static async Task<bool> RoundTrip(IBlockStore store, long offset, int length)
    {
        var old = await ReadAt(store, offset, length);
        var pattern = RandomNumberGenerator.GetBytes(length);
        await WriteAt(store, offset, pattern);
        bool landed = (await ReadAt(store, offset, length)).AsSpan().SequenceEqual(pattern);
        await WriteAt(store, offset, old);
        return landed && (await ReadAt(store, offset, length)).AsSpan().SequenceEqual(old);
    }

    /// <summary>
    /// Windows' online file system check of a volume, which changes nothing. Through the Storage module: chkdsk.exe
    /// itself cannot be started from the process this test runs under (Windows answers "access denied", elevated or not).
    /// </summary>
    static string ScanVolume(string root)
    {
        try
        {
            var (code, output) = NbdInterop.Run(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                ["-NoProfile", "-NonInteractive", "-Command", $"Repair-Volume -DriveLetter {root[0]} -Scan"], 300);
            return $"{code}: {string.Join(' ', output.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)).Trim()}";
        }
        catch (System.ComponentModel.Win32Exception e) { return "not run: " + e.Message; }
    }

    static void Diskpart(string work, string script, Action<string> log)
    {
        string path = Path.Combine(work, "diskpart.txt");
        File.WriteAllText(path, script + "\n");
        var (code, output) = NbdInterop.Run(Path.Combine(Environment.SystemDirectory, "diskpart.exe"), ["/s", path], 120);
        log($"diskpart ({script.Split('\n').Last()}) -> {code}");
        if (code != 0) throw new IOException("diskpart failed: " + output);
    }
}
