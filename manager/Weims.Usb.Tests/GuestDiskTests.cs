// SPDX-License-Identifier: GPL-2.0-or-later
// Group G, host side: gives a running VM one virtual USB disk after another over an image file, either opened by
// QEMU itself or served by this program's NBD server, as usb-bot or usb-uas. A script in the guest (in the shared
// folder) finds each disk by its name, measures it, ejects it and leaves a marker; then the next one is plugged.
using System.Diagnostics;
using System.Text.Json.Nodes;
using Weims.Core;
using Weims.Usb.Disk;

static class GuestDiskTests
{
    /// <summary>"bot-file", "uas-nbd", "bot-n4k" (NBD, 4096-byte sectors) and so on.</summary>
    public static async Task<int> Run(string config, string share, string images, IReadOnlyList<string> variants, long gib)
    {
        var vm = VmConfig.Load(config);
        Directory.CreateDirectory(images);
        string reports = Path.Combine(share, "reports");
        Directory.CreateDirectory(reports);
        using var log = new StreamWriter(Path.Combine(reports, "host.log"), append: true) { AutoFlush = true };
        void Log(string m) { var line = $"{DateTime.Now:HH:mm:ss} {m}"; Console.WriteLine(line); lock (log) log.WriteLine(line); }
        File.WriteAllText(Path.Combine(share, "variants.txt"), string.Join('\n', variants) + "\n");
        const int Port = 3;
        foreach (var v in variants)
        {
            string kind = v.StartsWith("uas") ? DiskPorts.Uas : DiskPorts.Bot;
            bool nbd = v.Contains("-n");
            int sector = v.EndsWith("4k") ? 4096 : 512;
            string image = Path.Combine(images, $"g-{v}.img");
            Blank(image, gib << 30, sector);
            foreach (var marker in new[] { "done-", "fail-" }) File.Delete(Path.Combine(reports, marker + v));
            var look = new DiskLook(sector, ReadOnly: false, Removable: false, "Weims", "WG-" + v);
            FileBlockStore? store = null;
            System.Net.Sockets.Socket? listener = null;
            Task<NbdEnd>? served = null;
            using var stop = new CancellationTokenSource();
            var serverLog = new List<string>();
            try
            {
                if (nbd)
                {
                    store = new FileBlockStore(image, readOnly: false, sector);
                    string socket = QmpEndpoint.PathFor("weims-disk-g-" + v);
                    QmpEndpoint.Prepare(socket, socket);
                    listener = NbdServer.Listen(socket);
                    served = new NbdServer(store, m => { lock (serverLog) serverLog.Add(m); }).Serve(listener, stop.Token);
                    await DiskPorts.PlugNode(vm, Port, DiskPorts.NbdNode(socket, false), look, kind);
                }
                else
                {
                    await DiskPorts.PlugNode(vm, Port, new JsonObject { ["driver"] = "raw", ["file"] = new JsonObject { ["driver"] = "file", ["filename"] = image.Replace('\\', '/') } }, look, kind);
                }
                Log($"{v}: plugged ({kind}, {(nbd ? "NBD" : "file")}, {sector}-byte sectors, {gib} GiB)");
                var t = Stopwatch.StartNew();
                string? outcome = null;
                while (outcome == null && t.Elapsed < TimeSpan.FromMinutes(20))
                {
                    if (File.Exists(Path.Combine(reports, "done-" + v))) outcome = "done";
                    else if (File.Exists(Path.Combine(reports, "fail-" + v))) outcome = "failed: " + File.ReadAllText(Path.Combine(reports, "fail-" + v)).Trim();
                    else if (!(await VmService.State(vm)).Running) outcome = "the VM stopped";
                    else await Task.Delay(1000);
                }
                Log($"{v}: guest {outcome ?? "timed out"} after {t.Elapsed.TotalSeconds:F0} s");
            }
            catch (Exception e) { Log($"{v}: {e.GetType().Name}: {e.Message}"); }
            finally
            {
                try { await DiskPorts.Unplug(vm, Port); Log($"{v}: unplugged"); } catch (Exception e) { Log($"{v}: unplug: {e.Message}"); }
                if (served != null)
                {
                    stop.CancelAfter(TimeSpan.FromSeconds(10));
                    try { Log($"{v}: server ended {await served}"); } catch (Exception e) { Log($"{v}: server: {e.Message}"); }
                    lock (serverLog) foreach (var line in serverLog.TakeLast(2)) Log($"{v}: server: {line}");
                }
                listener?.Dispose();
                store?.Dispose();
                File.Delete(image);
            }
        }
        Log("all variants done");
        return 0;
    }

    /// <summary>An image of zeroes with an empty GPT, so that macOS takes it for an initialised disk with nothing on it and asks nothing.</summary>
    static void Blank(string path, long length, int sector)
    {
        using (var f = new FileStream(path, FileMode.Create, FileAccess.Write))
        {
            var zero = new byte[8 << 20];
            for (long done = 0; done < length; done += zero.Length) f.Write(zero, 0, (int)Math.Min(zero.Length, length - done));
        }
        long lbas = length / sector;
        int entrySectors = 128 * 128 / sector;
        var entries = new byte[128 * 128];
        uint entriesCrc = Crc32(entries);
        byte[] Header(long current, long backup, long entriesAt)
        {
            var h = new byte[sector];
            "EFI PART"u8.CopyTo(h);
            BitConverter.GetBytes(0x00010000u).CopyTo(h, 8);
            BitConverter.GetBytes(92u).CopyTo(h, 12);
            BitConverter.GetBytes(current).CopyTo(h, 24);
            BitConverter.GetBytes(backup).CopyTo(h, 32);
            BitConverter.GetBytes(2L + entrySectors).CopyTo(h, 40);                // first usable
            BitConverter.GetBytes(lbas - 2 - entrySectors).CopyTo(h, 48);          // last usable
            Guid.NewGuid().ToByteArray().CopyTo(h, 56);
            BitConverter.GetBytes(entriesAt).CopyTo(h, 72);
            BitConverter.GetBytes(128u).CopyTo(h, 80);
            BitConverter.GetBytes(128u).CopyTo(h, 84);
            BitConverter.GetBytes(entriesCrc).CopyTo(h, 88);
            BitConverter.GetBytes(Crc32(h.AsSpan(0, 92))).CopyTo(h, 16);
            return h;
        }
        var mbr = new byte[sector];
        mbr[446 + 1] = 0x00; mbr[446 + 2] = 0x02; mbr[446 + 4] = 0xee; mbr[446 + 5] = 0xff; mbr[446 + 6] = 0xff; mbr[446 + 7] = 0xff;
        BitConverter.GetBytes(1u).CopyTo(mbr, 446 + 8);
        BitConverter.GetBytes((uint)Math.Min(lbas - 1, uint.MaxValue)).CopyTo(mbr, 446 + 12);
        mbr[510] = 0x55; mbr[511] = 0xaa;
        using var w = new FileStream(path, FileMode.Open, FileAccess.Write);
        void At(long lba, byte[] data) { w.Position = lba * sector; w.Write(data); }
        At(0, mbr);
        At(1, Header(1, lbas - 1, 2));
        At(lbas - 1, Header(lbas - 1, 1, lbas - 1 - entrySectors));
    }

    static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xffffffff;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++) crc = (crc >> 1) ^ (0xedb88320u & (uint)-(int)(crc & 1));
        }
        return ~crc;
    }
}
