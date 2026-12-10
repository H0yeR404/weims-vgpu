// SPDX-License-Identifier: GPL-2.0-or-later
using System.ComponentModel;
using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Weims.Core;
using Weims.Usb.Driver;

namespace Weims.Usb.Disk;

/// <summary>
/// The elevated part of giving a USB device's disk to a VM, one process per disk, started through UAC by its disk
/// session (<see cref="DiskAttach"/>) and ended with it. It finds the disk below the device and checks it may be
/// given (<see cref="DiskTarget"/>), makes Windows let go of it (<see cref="DiskHold"/>), and serves the whole disk
/// over NBD on a socket file in its own folder, which only the user who started the session may connect to. It
/// ends when the client (QEMU) goes, the session process goes, or the disk goes, and gives the disk back to Windows.
/// Its orders are its command line alone; the socket's path it makes itself. What it changed that outlives it (a
/// disk taken offline) is in its journal, which the next helper or a repair undoes.
/// </summary>
public sealed class DiskServeSession(string device, int parentPid, bool readOnly, Action<string> log)
{
    /// <summary>Exit codes: what the disk session tells the user. Shared values mean what they mean for <see cref="DriverSession"/>.</summary>
    public const int Ok = 0, Usage = 2, NotAdministrator = 3, Refused = 10, DiskInUse = 20, NoMedium = 21, SeveralDisks = 22, SystemDisk = 23, Gone = 24, NotRestored = 30;

    readonly string journalPath = HelperStore.JournalPath(device);
    HelperJournal journal = new();

    void Status(string state, string message)
    {
        log($"{state}: {message}");
        try { HelperStore.Write(HelperStore.StatusPath(device), new UsbHelperStatus(state, message, DateTime.UtcNow)); } catch (IOException) { }
    }

    void Save() => HelperStore.Write(journalPath, journal);

    public int Run()
    {
        DateTime parentStart;
        try { using var parent = Process.GetProcessById(parentPid); parentStart = parent.StartTime; }
        catch (ArgumentException) { log("the disk session has gone already"); return Usage; }
        DriverSession.RecoverStale(log);
        if (File.Exists(journalPath)) { Status(UsbHelperStatus.Failed, "Another session has this device."); return Refused; }
        Status(UsbHelperStatus.Preparing, "Checking the disk.");
        if (!device.StartsWith(@"USB\VID_", StringComparison.OrdinalIgnoreCase) || device.Contains("&MI_", StringComparison.OrdinalIgnoreCase) || !DeviceTree.Present(device))
        { Status(UsbHelperStatus.Failed, "The device is not a USB device that is plugged in."); return Refused; }
        var listed = UsbHost.List().FirstOrDefault(d => string.Equals(d.InstanceId, device, StringComparison.OrdinalIgnoreCase));
        if (listed == null) { Status(UsbHelperStatus.Failed, "Windows does not list the device."); return Refused; }
        if (listed.DiskRefusal is { } why) { Status(UsbHelperStatus.Failed, why); return Refused; }
        var choice = DiskTarget.Choose(device, DiskTarget.Read());
        if (!choice.Ok)
        {
            Status(UsbHelperStatus.Failed, choice.Message);
            return choice.Reason switch { UsbSessionState.NoMedium => NoMedium, UsbSessionState.SeveralDisks => SeveralDisks, UsbSessionState.SystemDisk => SystemDisk, _ => Refused };
        }
        var disk = choice.Disk!;
        log($"disk {disk.Number}: {disk.Vendor} {disk.Product}, {disk.Size >> 20} MiB, {disk.SectorSize}-byte sectors, {(disk.RemovableMedia ? "removable media" : "fixed")}, {choice.Volumes.Count} volume(s){(readOnly ? ", read-only" : "")}");

        journal = new HelperJournal { Device = device, DiskInstance = disk.Instance, HelperPid = Environment.ProcessId, Started = DateTime.UtcNow };
        Save();
        int code = -1;
        try { code = Serve(disk, choice.Volumes, parentStart); }
        finally
        {
            // Whatever ended the serving, the disk is Windows' again before the journal goes. A refusal keeps its
            // own message in the status, for the session to show why.
            if (Recover(journal, log))
            {
                File.Delete(journalPath);
                if (code is Ok or Gone) Status(UsbHelperStatus.Done, "Windows has the disk again.");
                else log("Windows has the disk again.");
            }
            else Save();
        }
        return File.Exists(journalPath) ? NotRestored : code;
    }

    int Serve(DiskEntry disk, IReadOnlyList<VolumeEntry> volumes, DateTime parentStart)
    {
        DiskHold hold;
        try
        {
            // A fixed disk is also taken offline, so that Windows mounts nothing the guest makes on it; media that
            // can be taken out (sticks, cards) cannot be, and are held by their volume locks alone.
            hold = DiskHold.Take(disk.Number, volumes, offline: !disk.RemovableMedia, log, () => { journal.OfflineDisk = disk.Number; Save(); });
        }
        catch (DiskInUseException e) { Status(UsbHelperStatus.Failed, e.Message); return DiskInUse; }
        catch (DiskGoneException e) { Status(UsbHelperStatus.Failed, e.Message); return Gone; }
        using (hold)
        {
            if (!hold.TookOffline && journal.OfflineDisk >= 0) { journal.OfflineDisk = -1; Save(); }
            using var store = new PhysicalDisk(disk.Number, readOnly);
            string socket = UsbSessions.HelperSocketPath(device);
            RemoveSocket(socket);
            using var listener = NbdServer.Listen(socket);
            try
            {
                AllowOnly(socket, ParentUser());
                using var stop = new CancellationTokenSource();
                var server = new NbdServer(store, m => log("nbd: " + m));
                var served = server.Serve(listener, stop.Token);
                Status(UsbHelperStatus.Ready, $"Serving the disk ({store.Length >> 20} MiB, {store.SectorSize}-byte sectors).");
                string why = "";
                while (!served.Wait(500))
                {
                    if (!ParentAlive(parentStart)) { why = "the disk session has ended"; break; }
                    if (!DeviceTree.Present(device)) { why = "the device was unplugged"; break; }
                }
                stop.Cancel();
                NbdEnd end;
                try { end = served.Wait(TimeSpan.FromSeconds(30)) ? served.Result : NbdEnd.Cancelled; }
                catch (AggregateException e) { log("serving: " + e.InnerException?.Message); end = NbdEnd.Closed; }
                log($"serving ended: {(why == "" ? end.ToString() : why)}");
                return end == NbdEnd.DiskGone || store.Gone || why == "the device was unplugged" ? Gone : Ok;
            }
            finally { listener.Dispose(); RemoveSocket(socket); }
        }
    }

    bool ParentAlive(DateTime start)
    {
        try { using var p = Process.GetProcessById(parentPid); return !p.HasExited && p.StartTime == start; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { return false; }
    }

    /// <summary>
    /// Puts back what a disk session's journal names: a disk it took offline is brought online, found by its device
    /// instance (its number may have changed). A disk that is not present needs nothing: offline was not persistent.
    /// True when nothing is left to undo.
    /// </summary>
    public static bool Recover(HelperJournal j, Action<string> log)
    {
        if (j.OfflineDisk < 0) return true;
        try
        {
            var disk = DiskTarget.Read().Disks.FirstOrDefault(d => string.Equals(d.Instance, j.DiskInstance, StringComparison.OrdinalIgnoreCase));
            if (disk == null) { log("the disk taken offline is not present; it will be online when it comes back"); j.OfflineDisk = -1; return true; }
            if (DiskHold.IsOffline(disk.Number)) DiskHold.Online(disk.Number, log);
            DiskHold.Rescan(disk.Number, log);
            j.OfflineDisk = -1;
            return true;
        }
        catch (IOException e) { log("the disk could not be brought online: " + e.Message); return false; }
    }

    /// <summary>Removes a socket file of this helper's naming in its folder, which a helper that was stopped left.</summary>
    static void RemoveSocket(string path)
    {
        try { if (Path.GetDirectoryName(path) == HelperStore.Folder && path.EndsWith(".sock", StringComparison.OrdinalIgnoreCase)) File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Lets the user who started the session read and write the socket (connecting needs writing), besides SYSTEM and
    /// Administrators; everyone else, who may read the folder, cannot connect. Set by name: a socket file cannot be opened.
    /// </summary>
    public static void AllowOnly(string socket, SecurityIdentifier user)
    {
        var s = new FileSecurity();
        s.SetAccessRuleProtection(true, false);
        s.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
        s.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
        s.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
        s.AddAccessRule(new(user, FileSystemRights.Read | FileSystemRights.Write, AccessControlType.Allow));
        new FileInfo(socket).SetAccessControl(s);
    }

    /// <summary>The account the disk session (the parent) runs as: with an administrator who is another account (over-the-shoulder UAC), that is not this process's.</summary>
    SecurityIdentifier ParentUser()
    {
        using var parent = Process.GetProcessById(parentPid);
        if (!OpenProcessToken(parent.Handle, 0x0008 /* TOKEN_QUERY */, out nint token)) throw new Win32Exception(Marshal.GetLastWin32Error(), "reading the disk session's account");
        try { using var identity = new WindowsIdentity(token); return identity.User!; }
        finally { CloseHandle(token); }
    }

    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint handle);
}
