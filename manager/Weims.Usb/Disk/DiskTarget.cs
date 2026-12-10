// SPDX-License-Identifier: GPL-2.0-or-later
using System.Buffers.Binary;
using System.Text;
using Microsoft.Win32;
using Weims.Core;

namespace Weims.Usb.Disk;

/// <summary>A disk Windows has, as the inventory saw it. No serial number is read.</summary>
/// <param name="UsbDevice">The USB device the disk hangs off (its instance ID), or null for a disk on another bus.</param>
/// <param name="HasMedium">Whether a medium is in: a card reader or a stick's slot can be empty.</param>
/// <param name="RemovableMedia">Whether Windows takes the medium for one that can be taken out (sticks, card readers) rather than a fixed disk.</param>
public sealed record DiskEntry(int Number, string Instance, string? UsbDevice, int BusType, long Size, int SectorSize, bool HasMedium, bool RemovableMedia, string Vendor, string Product);

/// <summary>A volume, the disks its extents lie on, and where it is mounted.</summary>
public sealed record VolumeEntry(string Name, IReadOnlyList<int> Disks, IReadOnlyList<string> Paths);

/// <summary>Every disk and volume, and the volumes Windows itself needs (system, boot, paging, hibernation, crash dump).</summary>
public sealed record DiskInventory(IReadOnlyList<DiskEntry> Disks, IReadOnlyList<VolumeEntry> Volumes, IReadOnlySet<string> Critical);

/// <summary>The outcome of choosing the disk of a USB device: the disk and its volumes, or why not, as a session reason code.</summary>
public sealed record DiskChoice(DiskEntry? Disk, IReadOnlyList<VolumeEntry> Volumes, string Reason, string Message)
{
    public bool Ok => Disk != null;
}

/// <summary>
/// Finds the disk below a USB device and decides whether it may be given to a VM. The decision is a pure function
/// over an inventory, so that it is tested without disks; reading the inventory is a separate step that needs no
/// administrator (every handle is opened without access rights).
/// </summary>
public static class DiskTarget
{
    static readonly Guid DiskInterface = new("53f56307-b6bf-11d0-94f2-00a0c91efb8b");

    /// <summary>
    /// The disk of the USB device, or a refusal: no disk or several disks below it; not on the USB bus; no medium; a
    /// volume Windows needs (system, boot, paging, hibernation, crash dump) on it; a volume on it that lies on
    /// another disk too, which Windows would lose half of.
    /// </summary>
    public static DiskChoice Choose(string usbDevice, DiskInventory inventory)
    {
        var below = inventory.Disks.Where(d => string.Equals(d.UsbDevice, usbDevice, StringComparison.OrdinalIgnoreCase)).ToList();
        if (below.Count == 0) return Refuse(UsbSessionState.Refused, "Windows shows no disk on this device.");
        if (below.Count > 1) return Refuse(UsbSessionState.SeveralDisks, $"The device has {below.Count} disks (a card reader with several slots); one disk a device is given.");
        var disk = below[0];
        if (disk.BusType != DiskIo.BusTypeUsb) return Refuse(UsbSessionState.Refused, $"The disk is not on the USB bus (bus type {disk.BusType}).");
        if (!disk.HasMedium || disk.Size <= 0) return Refuse(UsbSessionState.NoMedium, "There is no medium in the device.");
        var volumes = inventory.Volumes.Where(v => v.Disks.Contains(disk.Number)).ToList();
        if (volumes.Any(v => inventory.Critical.Contains(v.Name))) return Refuse(UsbSessionState.SystemDisk, "Windows itself uses this disk (its system, boot, paging or dump volume).");
        if (volumes.Any(v => v.Disks.Any(n => n != disk.Number))) return Refuse(UsbSessionState.Refused, "A volume on this disk lies on another disk too.");
        return new(disk, volumes, "", "");

        static DiskChoice Refuse(string reason, string message) => new(null, [], reason, message);
    }

    /// <summary>The volume (\\?\Volume{…}\) a path lies on, or null.</summary>
    public static string? VolumeOf(string path) => DiskIo.VolumeOf(path);

    /// <summary>Reads every present disk and volume. Needs no administrator.</summary>
    public static DiskInventory Read()
    {
        var disks = new List<DiskEntry>();
        foreach (var path in DiskIo.Interfaces(DiskInterface))
        {
            string? instance = DiskIo.InterfaceInstance(path);
            if (instance == null) continue;
            try
            {
                using var h = DiskIo.Open(path, read: false, write: false);
                int number = DiskIo.DeviceNumber(h);
                var (bus, removable, vendor, product) = Descriptor(h);
                long size = 0; int sector = 512; bool medium;
                try { (size, sector) = DiskIo.Geometry(h); medium = size > 0; }
                catch (DiskGoneException) { medium = false; }
                disks.Add(new(number, instance, DiskIo.UsbAncestor(instance), bus, size, sector, medium, removable, vendor, product));
            }
            catch (IOException) { } // gone between listing and opening
        }
        var volumes = new List<VolumeEntry>();
        foreach (var name in DiskIo.Volumes())
        {
            int[] on = [];
            try { using var v = DiskIo.Open(name.TrimEnd('\\'), read: false, write: false); on = DiskIo.VolumeDisks(v); }
            catch (IOException) { }
            volumes.Add(new(name, on, DiskIo.VolumePaths(name)));
        }
        return new(disks, volumes, CriticalVolumes(volumes));
    }

    /// <summary>Bus type, removable media, vendor and product from the storage device descriptor.</summary>
    static (int Bus, bool Removable, string Vendor, string Product) Descriptor(Microsoft.Win32.SafeHandles.SafeFileHandle disk)
    {
        var query = new byte[12]; // StorageDeviceProperty, PropertyStandardQuery
        var d = DiskIo.Control(disk, DiskIo.StorageQueryProperty, query, 1024, "reading the disk's descriptor");
        string At(int field)
        {
            int offset = d.Length >= field + 4 ? BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(field)) : 0;
            if (offset <= 0 || offset >= d.Length) return "";
            int end = Array.IndexOf(d, (byte)0, offset);
            return Encoding.ASCII.GetString(d, offset, (end < 0 ? d.Length : end) - offset).Trim();
        }
        return (d.Length >= 32 ? BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(28)) : 0, d.Length > 10 && d[10] != 0, At(12), At(16));
    }

    /// <summary>The volumes Windows needs: its own (which also holds the hibernation file), the boot partition, and those holding page or dump files.</summary>
    static HashSet<string> CriticalVolumes(IReadOnlyList<VolumeEntry> volumes)
    {
        var critical = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? path) { if (!string.IsNullOrWhiteSpace(path) && DiskIo.VolumeOf(path) is { } v) critical.Add(v); }
        Add(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        Add(Environment.SystemDirectory);
        try
        {
            using (var setup = Registry.LocalMachine.OpenSubKey(@"SYSTEM\Setup"))
                if (setup?.GetValue("SystemPartition") is string boot)
                    foreach (var v in volumes) if (string.Equals(DiskIo.KernelName(v.Name), boot, StringComparison.OrdinalIgnoreCase)) critical.Add(v.Name);
            using (var memory = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management"))
                foreach (var file in (memory?.GetValue("ExistingPageFiles") as string[] ?? []).Concat(memory?.GetValue("PagingFiles") as string[] ?? []))
                {
                    // "\??\C:\pagefile.sys" or "C:\pagefile.sys 0 0"
                    var path = file.Replace(@"\??\", "").Split(' ')[0];
                    if (path.Length >= 2 && path[1] == ':') Add(path[..2] + "\\");
                }
            using (var crash = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\CrashControl"))
                foreach (var name in new[] { "DumpFile", "DedicatedDumpFile", "MinidumpDir" })
                    if (crash?.GetValue(name) is string p) Add(Environment.ExpandEnvironmentVariables(p));
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        return critical;
    }
}
