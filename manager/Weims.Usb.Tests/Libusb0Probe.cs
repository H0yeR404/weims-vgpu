// SPDX-License-Identifier: GPL-2.0-or-later
using System.Buffers.Binary;
using System.ComponentModel;
using Weims.Usb.Devices;
using Weims.Usb.Redir;

/// <summary>
/// Talks to one real USB stick through libusb0.sys, for the driver trial (logs\usb-ip\driver-trial): its
/// descriptors alone while Windows still runs the disk, or bulk-only SCSI commands once Windows has let go of it.
/// The write check, when asked for, writes one block outside every partition and puts its old bytes back.
/// </summary>
static class Libusb0Probe
{
    public static int Run(string ids, bool scsi, long writeBlock)
    {
        ushort vendor = Convert.ToUInt16(ids[..4], 16), product = Convert.ToUInt16(ids[5..], 16);
        var all = Libusb0.List().ToList();
        Console.WriteLine($"libusb0 devices: {all.Count}");
        foreach (var (path, d) in all) Console.WriteLine($"  {path} {BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(8)):x4}:{BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(10)):x4}");
        using var dev = Libusb0.Find(vendor, product);
        if (dev == null) { Console.WriteLine($"FAIL no libusb0 device with {ids}"); return 1; }
        var dd = dev.GetDescriptor(1, 0, 18);
        Console.WriteLine($"PASS device descriptor through {dev.Path}: USB {dd[3]:x}.{dd[2]:x2}, class {dd[4]:x2}, max packet 0 {dd[7]}, {dd[17]} configuration(s)");
        var head = dev.GetDescriptor(2, 0, 9);
        var full = dev.GetDescriptor(2, 0, BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(2)));
        var config = UsbConfiguration.Parse(full);
        var bot = config?.Settings.FirstOrDefault(s => s.Class == 8 && s.SubClass == 6 && s.Protocol == 0x50);
        Console.WriteLine($"PASS configuration descriptor, {full.Length} bytes, value {config?.Value}; bulk-only SCSI interface: {(bot == null ? "none" : $"{bot.Interface}")}");
        if (!scsi) return 0;
        if (config == null || bot == null) { Console.WriteLine("FAIL no bulk-only SCSI interface"); return 1; }
        var bulkIn = bot.Endpoints.First(e => e.Type == 2 && (e.Address & 0x80) != 0);
        var bulkOut = bot.Endpoints.First(e => e.Type == 2 && (e.Address & 0x80) == 0);
        dev.SetConfiguration(config.Value);
        Console.WriteLine($"PASS libusb0 selected configuration {config.Value} (endpoints in {bulkIn.Address:x2}, out {bulkOut.Address:x2}, {bulkIn.MaxPacketSize} bytes)");
        dev.ClaimInterface(bot.Interface);
        try
        {
            var s = new Scsi(dev, bulkIn, bulkOut);
            var inquiry = new byte[36];
            Check(s.Command([0x12, 0, 0, 0, 36, 0], inquiry, true) == 0, "INQUIRY", $"'{System.Text.Encoding.ASCII.GetString(inquiry, 8, 24).Trim()}'");
            int ready = -1;
            for (int i = 0; i < 5 && ready != 0; i++)
            {
                ready = s.Command([0, 0, 0, 0, 0, 0], null, false);
                if (ready != 0) s.Command([0x03, 0, 0, 0, 18, 0], new byte[18], true);
            }
            Check(ready == 0, "TEST UNIT READY", "");
            var capacity = new byte[8];
            Check(s.Command([0x25, 0, 0, 0, 0, 0, 0, 0, 0, 0], capacity, true) == 0, "READ CAPACITY(10)", "");
            long last = BinaryPrimitives.ReadUInt32BigEndian(capacity); int size = (int)BinaryPrimitives.ReadUInt32BigEndian(capacity.AsSpan(4));
            Console.WriteLine($"     {last + 1} blocks of {size} bytes = {(last + 1) * size / 1e9:F1} GB");
            var gpt = s.Read(1, size);
            Check(gpt != null && System.Text.Encoding.ASCII.GetString(gpt, 0, 8) == "EFI PART", "READ(10) block 1 holds the GPT header", "");
            var many = s.Read(2048, size, 128);
            Check(many != null && many.Length == 128 * size, "READ(10) of 64 KiB at the partition's start", "");
            // exFAT's boot sector: "EXFAT   " at 3, VolumeFlags at 106, whose bit 1 is VolumeDirty (set while a system has it mounted and has not dismounted it cleanly).
            var boot = many!;
            if (System.Text.Encoding.ASCII.GetString(boot, 3, 8) == "EXFAT   ")
                Console.WriteLine($"     exFAT at block 2048: VolumeFlags {BinaryPrimitives.ReadUInt16LittleEndian(boot.AsSpan(106)):x4}, dirty {((boot[106] & 2) != 0 ? "yes" : "no")}");
            if (writeBlock > 0)
            {
                // The lowest first block of any partition the GPT's entries name: the write stays below it.
                long entriesAt = BinaryPrimitives.ReadInt64LittleEndian(gpt!.AsSpan(72));
                int entryCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(gpt.AsSpan(80)), entrySize = (int)BinaryPrimitives.ReadUInt32LittleEndian(gpt.AsSpan(84));
                var entries = s.Read(entriesAt, size, (entryCount * entrySize + size - 1) / size)!;
                long firstPartition = long.MaxValue;
                for (int e = 0; e < entryCount; e++)
                    if (entries.AsSpan(e * entrySize, 16).IndexOfAnyExcept((byte)0) >= 0)
                        firstPartition = Math.Min(firstPartition, BinaryPrimitives.ReadInt64LittleEndian(entries.AsSpan(e * entrySize + 32)));
                long entriesEnd = entriesAt + (entryCount * entrySize + size - 1) / size;
                Console.WriteLine($"     GPT: entries at blocks {entriesAt}..{entriesEnd - 1}, first partition at block {firstPartition}");
                if (writeBlock < entriesEnd || writeBlock >= firstPartition) { Console.WriteLine($"FAIL block {writeBlock} is not between the GPT's entries and its first partition"); return 1; }
                var old = s.Read(writeBlock, size)!;
                var pattern = new byte[size];
                for (int i = 0; i < size; i++) pattern[i] = (byte)(i * 13 + 7);
                Check(s.Write(writeBlock, pattern), $"WRITE(10) block {writeBlock}", "");
                Check(s.Read(writeBlock, size)!.AsSpan().SequenceEqual(pattern), "the block reads back as written", "");
                Check(s.Write(writeBlock, old), "the block's old bytes written back", "");
                Check(s.Read(writeBlock, size)!.AsSpan().SequenceEqual(old), "the block reads back as it was", "");
                Check(s.Command([0x35, 0, 0, 0, 0, 0, 0, 0, 0, 0], null, false) == 0, "SYNCHRONIZE CACHE", "");
            }
            Console.WriteLine($"commands sent: {s.Sent}");
            return 0;
        }
        finally { try { dev.ReleaseInterface(bot.Interface); } catch (Win32Exception e) { Console.WriteLine("release: " + e.Message); } }
    }

    /// <summary>
    /// The same stick through <see cref="Libusb0Device"/>, the backend the guest is given, with overlapped
    /// transfers: INQUIRY, then 64 reads of 64 KiB with the next command's transfers queued while one is in flight.
    /// Reads only.
    /// </summary>
    public static async Task<int> RunDevice(string ids)
    {
        var found = Libusb0.List().Where(d => $"{BinaryPrimitives.ReadUInt16LittleEndian(d.Descriptor.AsSpan(8)):x4}:{BinaryPrimitives.ReadUInt16LittleEndian(d.Descriptor.AsSpan(10)):x4}" == ids).ToList();
        if (found.Count != 1) { Console.WriteLine($"FAIL expected one libusb0 device {ids}, found {found.Count}"); return 1; }
        byte value;
        using (var probe = Libusb0.Open(found[0].Path)) value = probe.GetConfiguration();
        await using var dev = new Libusb0Device(found[0].Path, value, null, m => Console.WriteLine("  device: " + m));
        var config = UsbConfiguration.Parse(dev.ActiveConfiguration.Span)!;
        var bot = config.Settings.First(s => s.Class == 8 && s.Protocol == 0x50);
        byte bulkIn = bot.Endpoints.First(e => (e.Address & 0x80) != 0).Address, bulkOut = bot.Endpoints.First(e => (e.Address & 0x80) == 0).Address;
        Console.WriteLine($"PASS Libusb0Device opened: speed {dev.Speed}, configuration {value}, {dev.ActiveConfiguration.Length} bytes, endpoints {bulkIn:x2}/{bulkOut:x2}");
        var lun = new byte[1];
        var r = await dev.Control(new(0xa1, 0xfe, 0, bot.Interface, 1), lun, default);
        Console.WriteLine($"{(r.Status == UsbStatus.Success ? "PASS" : "INFO")} GET MAX LUN by a class control transfer: {r.Status}, {(r.Length == 1 ? lun[0] : -1)}");
        uint tag = 1;
        byte[] Cbw(byte[] cdb, int length, bool toHost)
        {
            var c = new byte[31];
            BinaryPrimitives.WriteUInt32LittleEndian(c, 0x43425355); BinaryPrimitives.WriteUInt32LittleEndian(c.AsSpan(4), ++tag);
            BinaryPrimitives.WriteUInt32LittleEndian(c.AsSpan(8), (uint)length); c[12] = (byte)(toHost ? 0x80 : 0); c[14] = (byte)cdb.Length; cdb.CopyTo(c, 15);
            return c;
        }
        var inquiry = new byte[36]; var csw = new byte[13];
        var t1 = dev.Transfer(bulkOut, Cbw([0x12, 0, 0, 0, 36, 0], 36, true), default);
        var t2 = dev.Transfer(bulkIn, inquiry, default);
        var t3 = dev.Transfer(bulkIn, csw, default);
        await Task.WhenAll(t1, t2, t3);
        Console.WriteLine($"{(t2.Result.Status == UsbStatus.Success && t3.Result.Length == 13 && csw[12] == 0 ? "PASS" : "FAIL")} INQUIRY with its three transfers in flight together: '{System.Text.Encoding.ASCII.GetString(inquiry, 8, 24).Trim()}'");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        int ok = 0; long bytes = 0;
        for (int i = 0; i < 64; i++)
        {
            var cdb = new byte[10]; cdb[0] = 0x28; BinaryPrimitives.WriteUInt32BigEndian(cdb.AsSpan(2), (uint)(2048 + i * 128)); BinaryPrimitives.WriteUInt16BigEndian(cdb.AsSpan(7), 128);
            var data = new byte[65536]; var status = new byte[13];
            var a = dev.Transfer(bulkOut, Cbw(cdb, data.Length, true), default);
            var b = dev.Transfer(bulkIn, data, default);
            var c = dev.Transfer(bulkIn, status, default);
            await Task.WhenAll(a, b, c);
            if (b.Result.Status == UsbStatus.Success && b.Result.Length == data.Length && c.Result.Length == 13 && status[12] == 0) { ok++; bytes += b.Result.Length; }
        }
        Console.WriteLine($"{(ok == 64 ? "PASS" : "FAIL")} 64 reads of 64 KiB: {ok} whole, {bytes / 1048576.0 / watch.Elapsed.TotalSeconds:F1} MB/s");
        return ok == 64 ? 0 : 1;
    }

    static void Check(bool ok, string what, string detail)
    {
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {what} {detail}");
        if (!ok) throw new Exception("FAIL: " + what);
    }

    /// <summary>USB mass storage bulk-only transport: a command block wrapper out, the data, a status wrapper in.</summary>
    sealed class Scsi(Libusb0 dev, UsbEndpoint bulkIn, UsbEndpoint bulkOut)
    {
        uint tag = 0x5745494d;
        public int Sent;

        public int Command(byte[] cdb, byte[]? data, bool toHost)
        {
            Sent++;
            var cbw = new byte[31];
            BinaryPrimitives.WriteUInt32LittleEndian(cbw, 0x43425355);
            BinaryPrimitives.WriteUInt32LittleEndian(cbw.AsSpan(4), ++tag);
            BinaryPrimitives.WriteUInt32LittleEndian(cbw.AsSpan(8), (uint)(data?.Length ?? 0));
            cbw[12] = (byte)(toHost ? 0x80 : 0); cbw[14] = (byte)cdb.Length;
            cdb.CopyTo(cbw, 15);
            dev.Write(bulkOut.Address, cbw);
            if (data is { Length: > 0 })
            {
                try
                {
                    if (toHost)
                    {
                        int packet = bulkIn.MaxPacketSize;
                        var buffer = new byte[(data.Length + packet - 1) / packet * packet];
                        int n = dev.Read(bulkIn.Address, buffer);
                        Array.Copy(buffer, data, Math.Min(n, data.Length));
                    }
                    else dev.Write(bulkOut.Address, data);
                }
                catch (Win32Exception) { dev.ResetEndpoint(toHost ? bulkIn.Address : bulkOut.Address); }
            }
            var csw = new byte[Math.Max(bulkIn.MaxPacketSize, (ushort)64)];
            int got;
            try { got = dev.Read(bulkIn.Address, csw); }
            catch (Win32Exception) { dev.ResetEndpoint(bulkIn.Address); got = dev.Read(bulkIn.Address, csw); }
            if (got < 13 || BinaryPrimitives.ReadUInt32LittleEndian(csw) != 0x53425355 || BinaryPrimitives.ReadUInt32LittleEndian(csw.AsSpan(4)) != tag)
                throw new InvalidDataException($"bad command status wrapper ({got} bytes)");
            return csw[12];
        }

        static byte[] Rw(byte op, long block, int count)
        {
            var cdb = new byte[10]; cdb[0] = op;
            BinaryPrimitives.WriteUInt32BigEndian(cdb.AsSpan(2), (uint)block);
            BinaryPrimitives.WriteUInt16BigEndian(cdb.AsSpan(7), (ushort)count);
            return cdb;
        }

        public byte[]? Read(long block, int size, int count = 1)
        {
            var data = new byte[size * count];
            return Command(Rw(0x28, block, count), data, true) == 0 ? data : null;
        }

        public bool Write(long block, byte[] data) => Command(Rw(0x2a, block, 1), data, false) == 0;
    }
}
