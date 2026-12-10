// SPDX-License-Identifier: GPL-2.0-or-later
// K0: which disk of a USB device may be given to a VM, decided over a made-up inventory; no disk is opened.
using Weims.Core;
using Weims.Usb.Disk;

static class DiskTargetTests
{
    const string Stick = @"USB\VID_346D&PID_5678\S1", Enclosure = @"USB\VID_0BDA&PID_9210\E1", Reader = @"USB\VID_05E3&PID_0751\R1";

    static DiskEntry Disk(int n, string? usb, int bus = 7, bool medium = true, bool removable = false) =>
        new(n, usb == null ? $@"SCSI\DISK&VEN_NVME\{n}" : $@"USBSTOR\DISK&VEN_TEST\{n}", usb, bus, medium ? 64L << 30 : 0, 512, medium, removable, "TEST", "DISK");

    static VolumeEntry Volume(string id, params int[] disks) => new($@"\\?\Volume{{{id}}}\", disks, [id + ":\\"]);

    public static void Run(Action<bool, string> Check)
    {
        var system = Volume("sys", 0);
        var esp = Volume("esp", 0);
        var data = Volume("data", 1);
        var usbData = Volume("usb", 2);
        var critical = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { system.Name, esp.Name };
        DiskInventory Inventory(IEnumerable<DiskEntry> disks, IEnumerable<VolumeEntry> volumes, IEnumerable<string>? extraCritical = null) =>
            new([Disk(0, null, bus: 17), Disk(1, null, bus: 17), .. disks], [system, esp, data, .. volumes], new HashSet<string>(critical.Concat(extraCritical ?? []), StringComparer.OrdinalIgnoreCase));

        var ok = DiskTarget.Choose(Stick, Inventory([Disk(2, Stick, removable: true)], [usbData]));
        Check(ok.Ok && ok.Disk!.Number == 2 && ok.Volumes.Count == 1 && ok.Volumes[0] == usbData, "K0 a USB stick with one volume of its own is given, with that volume to let go of");
        var raw = DiskTarget.Choose(Enclosure, Inventory([Disk(3, Enclosure)], []));
        Check(raw.Ok && raw.Volumes.Count == 0, "K0 a USB disk with no volume Windows knows (APFS, empty) is given, with nothing to let go of");
        Check(DiskTarget.Choose(Stick, Inventory([Disk(2, Enclosure)], [])).Reason == UsbSessionState.Refused, "K0 a USB device with no disk below it is refused");
        Check(DiskTarget.Choose(Reader, Inventory([Disk(4, Reader), Disk(5, Reader)], [])).Reason == UsbSessionState.SeveralDisks, "K0 a device with two disks (a card reader with two slots) is refused as several disks");
        Check(DiskTarget.Choose(Reader, Inventory([Disk(4, Reader, medium: false, removable: true)], [])).Reason == UsbSessionState.NoMedium, "K0 a card reader with no card is refused as having no medium");
        Check(DiskTarget.Choose(Stick, Inventory([Disk(2, Stick, bus: 17)], [])).Reason == UsbSessionState.Refused, "K0 a disk whose bus is not USB is refused even below a USB device");
        Check(DiskTarget.Choose(Stick, Inventory([Disk(2, Stick)], [usbData], [usbData.Name])).Reason == UsbSessionState.SystemDisk, "K0 a USB disk holding a volume Windows needs (Windows To Go, a page file there) is refused as Windows' own");
        var spanning = Volume("span", 2, 1);
        Check(DiskTarget.Choose(Stick, Inventory([Disk(2, Stick)], [spanning])).Reason == UsbSessionState.Refused, "K0 a USB disk with a volume that lies on another disk too is refused");
        var bootOnUsb = Volume("boot", 2);
        Check(DiskTarget.Choose(Stick, Inventory([Disk(2, Stick)], [bootOnUsb], [bootOnUsb.Name])).Reason == UsbSessionState.SystemDisk, "K0 a USB disk holding the boot partition is refused");
        Check(DiskTarget.Choose(Stick.ToLowerInvariant(), Inventory([Disk(2, Stick)], [usbData])).Ok, "K0 instance IDs are matched without regard to case");

        // The real inventory, read without an administrator: whatever disks this computer has, the Windows disk is marked.
        var real = DiskTarget.Read();
        var windows = DiskTarget.VolumeOf(Environment.SystemDirectory);
        Check(real.Disks.Count > 0 && windows != null && real.Critical.Contains(windows) && real.Volumes.Any(v => v.Name == windows && v.Disks.Count > 0),
            $"K0 this computer's inventory reads without an administrator: {real.Disks.Count} disk(s), {real.Volumes.Count} volume(s), {real.Critical.Count} needed by Windows, the Windows volume among them and on a disk");
        var systemDisks = real.Volumes.Where(v => v.Name == windows).SelectMany(v => v.Disks).ToHashSet();
        Check(real.Disks.Where(d => systemDisks.Contains(d.Number)).All(d => d.UsbDevice == null || !DiskTarget.Choose(d.UsbDevice, real).Ok), "K0 the disk Windows runs from is never offered");
    }

    /// <summary>Lists this computer's disks as the helper sees them, instance IDs masked; nothing is opened for reading.</summary>
    public static void Print()
    {
        var inventory = DiskTarget.Read();
        foreach (var d in inventory.Disks.OrderBy(d => d.Number))
        {
            var volumes = inventory.Volumes.Where(v => v.Disks.Contains(d.Number)).ToList();
            var choice = d.UsbDevice == null ? null : DiskTarget.Choose(d.UsbDevice, inventory);
            Console.WriteLine($"disk {d.Number}: bus {d.BusType}, {d.Size / (1 << 20)} MiB, {d.SectorSize}-byte sectors, medium {(d.HasMedium ? "yes" : "no")}, removable media {(d.RemovableMedia ? "yes" : "no")}, '{d.Vendor}' '{d.Product}', " +
                $"usb {(d.UsbDevice == null ? "-" : Weims.Usb.Driver.DriverSession.Mask(d.UsbDevice))}; volumes {string.Join(", ", volumes.Select(v => string.Join('/', v.Paths) is { Length: > 0 } p ? p : "(no letter)"))}" +
                $"{(volumes.Any(v => inventory.Critical.Contains(v.Name)) ? "; needed by Windows" : "")}{(choice == null ? "" : choice.Ok ? "; could be given" : "; refused: " + choice.Reason)}");
        }
    }
}
