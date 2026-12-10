// SPDX-License-Identifier: GPL-2.0-or-later
using Microsoft.Win32.SafeHandles;

namespace Weims.Usb.Disk;

/// <summary>Windows has a file or a window open on a volume of the disk: nothing was changed.</summary>
public sealed class DiskInUseException(string message) : IOException(message);

/// <summary>
/// Makes Windows let go of a disk's volumes and keeps it so until disposed, so that the disk can be written whole
/// and nothing in Windows reads or writes it meanwhile. Each volume is locked (which fails while anything has a file
/// open on it, and then nothing is changed) and dismounted; the locks are held. With <c>offline</c> the disk is also
/// taken offline, not persistently: then Windows mounts nothing on it either, not even partitions the guest makes;
/// a disk plugged in again, or Windows restarting, ends that by itself. Letting go asks Windows to read the disk's
/// partition table again, so what the guest changed is seen. Needs an administrator.
/// </summary>
public sealed class DiskHold : IDisposable
{
    readonly int disk;
    readonly Action<string> log;
    readonly List<(string Name, SafeFileHandle Handle)> locked = [];
    bool released;

    /// <summary>Whether this hold took the disk offline (and so brings it online again).</summary>
    public bool TookOffline { get; private set; }

    DiskHold(int disk, Action<string> log) { this.disk = disk; this.log = log; }

    /// <param name="beforeOffline">Called before the disk is taken offline, to write the recovery journal.</param>
    public static DiskHold Take(int disk, IReadOnlyList<VolumeEntry> volumes, bool offline, Action<string> log, Action? beforeOffline = null)
    {
        var hold = new DiskHold(disk, log);
        try
        {
            foreach (var v in volumes) hold.Lock(v);
            foreach (var (name, handle) in hold.locked)
                if (!DiskIo.TryControl(handle, DiskIo.DismountVolume, null, 0, out _, out int e)) throw DiskIo.Error(e, "dismounting " + Short(name));
            if (offline)
            {
                using var h = DiskIo.Open($@"\\.\PhysicalDrive{disk}", read: true, write: true);
                if ((DiskIo.Attributes(h) & DiskIo.AttributeOffline) != 0) log($"disk {disk} is offline already; left as it is");
                else
                {
                    beforeOffline?.Invoke();
                    DiskIo.SetOffline(h, true);
                    hold.TookOffline = true;
                    log($"disk {disk} taken offline (not persistent)");
                }
            }
            log($"disk {disk}: {volumes.Count} volume(s) locked and dismounted");
            return hold;
        }
        catch { hold.Dispose(); throw; }
    }

    void Lock(VolumeEntry v)
    {
        SafeFileHandle handle;
        try { handle = DiskIo.Open(v.Name.TrimEnd('\\'), read: true, write: true); }
        catch (DiskGoneException) { log($"{Short(v.Name)} has gone; nothing to lock"); return; }
        // Explorer, the indexer or an antivirus may hold a volume for a moment after it appeared.
        for (int attempt = 0; ; attempt++)
        {
            if (DiskIo.TryControl(handle, DiskIo.LockVolume, null, 0, out _, out int error)) break;
            if (attempt < 10 && error is 5 or 32) { Thread.Sleep(300); continue; }
            handle.Dispose();
            if (error is 5 or 32) throw new DiskInUseException($"{Short(v.Name)} ({string.Join(' ', v.Paths)}) could not be locked: something has a file open on it.");
            throw DiskIo.Error(error, "locking " + Short(v.Name));
        }
        locked.Add((v.Name, handle));
    }

    static string Short(string volume) => volume.Length > 20 ? "volume " + volume[11..19] + "…" : volume;

    /// <summary>Gives the disk back to Windows: online again if this hold took it offline, the volumes unlocked, the partition table read again.</summary>
    public void Dispose()
    {
        if (released) return;
        released = true;
        if (TookOffline)
        {
            try { Online(disk, log); TookOffline = false; }
            catch (IOException e) { log($"disk {disk} could not be brought online: {e.Message}"); }
        }
        foreach (var (name, handle) in locked)
        {
            DiskIo.TryControl(handle, DiskIo.UnlockVolume, null, 0, out _, out _);
            handle.Dispose();
        }
        if (locked.Count > 0) log($"disk {disk}: {locked.Count} volume(s) unlocked");
        locked.Clear();
        Rescan(disk, log);
    }

    /// <summary>Brings a disk online (not persistently); for the hold's end and for recovery after a helper that was stopped.</summary>
    public static void Online(int disk, Action<string> log)
    {
        using var h = DiskIo.Open($@"\\.\PhysicalDrive{disk}", read: true, write: true);
        for (int attempt = 0; ; attempt++)
        {
            try { DiskIo.SetOffline(h, false); break; }
            catch (IOException) when (attempt < 5) { Thread.Sleep(300); }
        }
        log($"disk {disk} online again");
    }

    /// <summary>Asks Windows to read the disk's partition table again, so that partitions the guest made or removed are seen.</summary>
    public static void Rescan(int disk, Action<string> log)
    {
        try
        {
            using var h = DiskIo.Open($@"\\.\PhysicalDrive{disk}", read: true, write: false);
            if (!DiskIo.TryControl(h, DiskIo.DiskUpdateProperties, null, 0, out _, out int e)) log($"disk {disk}: the partition table was not read again ({e})");
        }
        catch (IOException e) { log($"disk {disk}: not rescanned: {e.Message}"); }
    }

    /// <summary>Whether the disk is offline now.</summary>
    public static bool IsOffline(int disk)
    {
        using var h = DiskIo.Open($@"\\.\PhysicalDrive{disk}", read: false, write: false);
        return (DiskIo.Attributes(h) & DiskIo.AttributeOffline) != 0;
    }
}
