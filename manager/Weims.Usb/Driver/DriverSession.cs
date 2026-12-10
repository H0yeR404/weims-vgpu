// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32;

namespace Weims.Usb.Driver;

/// <summary>
/// The elevated part of giving a USB device to a VM, one process per device, started through UAC by its forwarder
/// and ended with it. It makes libusb-win32's driver (libusb0.sys) an upper filter of the device, so that every
/// request the forwarder sends goes straight to the device, and keeps Windows' own functions of the device (a
/// disk, an iPhone's photo and usbmux interfaces) disabled so that nothing in Windows talks to it meanwhile. When
/// the forwarder ends, crashed or not, it puts everything back. Its orders are its command line alone, which the
/// user approved; it reads nothing from the guest and nothing a user could have written.
/// </summary>
public sealed class DriverSession(string device, int parentPid, Action<string> log)
{
    /// <summary>libusb-win32 1.4.0.2's amd64 driver, signed by Microsoft's hardware program; the one file this helper puts into System32.</summary>
    public const string DriverSha256 = "CDA0070FE4F7C5DE5D3BB06FA6D7E29E6F6740C0F2FA319FB5C1AF235D78D616";
    public const string ServiceName = "libusb0";
    const string SystemFile = "weims-libusb0.sys";
    static string ImagePath => @"System32\drivers\" + SystemFile;
    static string SystemCopy => Path.Combine(Environment.SystemDirectory, "drivers", SystemFile);
    public static string BundledDriver => Path.Combine(AppContext.BaseDirectory, "drivers", "libusb-win32", "libusb0.sys");

    /// <summary>Exit codes: what the forwarder tells the user.</summary>
    public const int Ok = 0, Usage = 2, NotAdministrator = 3, Refused = 10, ForeignDriver = 11, BadDriverFile = 12, DiskInUse = 20, NotRestored = 30;

    readonly string journalPath = HelperStore.JournalPath(device);
    HelperJournal journal = new();
    bool replug;
    /// <summary>When the device last arrived as the preparation ended: a later arrival is the replug the user was asked for.</summary>
    long preparedArrival;
    /// <summary>Children that would be disabled only at the device's next start, and the arrival they were tried in.</summary>
    readonly HashSet<string> waiting = new(StringComparer.OrdinalIgnoreCase);
    long waitingArrival;

    public static bool Elevated() { using var me = WindowsIdentity.GetCurrent(); return new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator); }

    void Status(string state, string message)
    {
        log($"{state}: {message}");
        try { HelperStore.Write(HelperStore.StatusPath(device), new Weims.Core.UsbHelperStatus(state, message, DateTime.UtcNow)); } catch (IOException) { }
    }

    void Save() => HelperStore.Write(journalPath, journal);

    /// <summary>Runs the session to its end: prepares, holds while the forwarder lives, restores. Returns the exit code.</summary>
    public int Run()
    {
        DateTime parentStart;
        try { using var parent = Process.GetProcessById(parentPid); parentStart = parent.StartTime; }
        catch (ArgumentException) { log("the forwarder has gone already"); return Usage; }
        RecoverStale(log);
        if (File.Exists(journalPath))
        {
            // A session for this device that is still alive has its helper; a second one would undo its changes.
            Status(Weims.Core.UsbHelperStatus.Failed, "Another session has this device."); return Refused;
        }
        int code = Prepare();
        if (code != Ok) { Restore(); RemoveServiceIfUnused(log); return code; }
        Hold(parentStart);
        return Restore() ? Ok : NotRestored;
    }

    int Prepare()
    {
        Status(Weims.Core.UsbHelperStatus.Preparing, "Preparing the device.");
        if (!device.StartsWith(@"USB\VID_", StringComparison.OrdinalIgnoreCase) || device.Contains("&MI_", StringComparison.OrdinalIgnoreCase) || !DeviceTree.Present(device))
        { Status(Weims.Core.UsbHelperStatus.Failed, "The device is not a USB device that is plugged in."); return Refused; }
        var listed = Weims.Core.UsbHost.List().FirstOrDefault(d => string.Equals(d.InstanceId, device, StringComparison.OrdinalIgnoreCase));
        if (listed == null) { Status(Weims.Core.UsbHelperStatus.Failed, "Windows does not list the device."); return Refused; }
        if (listed.Refusal is { } why) { Status(Weims.Core.UsbHelperStatus.Failed, why); return Refused; }
        var upper = DeviceTree.Filters(device, true);
        if (upper.Contains(ServiceName, StringComparer.OrdinalIgnoreCase)) { Status(Weims.Core.UsbHelperStatus.Failed, "libusb0 is already a filter of this device; it is not this helper's to change."); return ForeignDriver; }
        if (!ServiceReady(out int driver)) return driver;

        journal = new HelperJournal { Device = device, UpperOriginal = upper, LowerOriginal = DeviceTree.Filters(device, false), HelperPid = Environment.ProcessId, Started = DateTime.UtcNow };
        Save();
        log($"device: {DeviceTree.Description(device)} ({DeviceTree.Service(device)}, {DeviceTree.Status(device)}); upper '{string.Join(',', journal.UpperOriginal)}', lower '{string.Join(',', journal.LowerOriginal)}'");
        if (DisableChildren() is int refused and not Ok) return refused;

        journal.FiltersSet = true; Save();
        DeviceTree.SetFilters(device, true, [.. journal.UpperOriginal, ServiceName]);
        // Apple's lower filter takes part in its devices' mode switches; upstream's draft PR 201 takes it out too.
        DeviceTree.SetFilters(device, false, [.. journal.LowerOriginal.Where(f => !f.Equals("AppleLowerFilter", StringComparison.OrdinalIgnoreCase))]);
        int restart = PnpUtil("/restart-device", device);
        if (restart == 3010) replug = true;
        else WaitStarted();
        if (DisableChildren() is int again and not Ok) return again;
        preparedArrival = DeviceTree.Arrival(device);
        Status(replug ? Weims.Core.UsbHelperStatus.Replug : Weims.Core.UsbHelperStatus.Ready, replug
            ? "Windows could not restart the device while something used it. Unplug it and plug it in again."
            : "The device is ready.");
        return Ok;
    }

    /// <summary>
    /// Disables the device's children that are not disabled yet. A disk Windows will not let go of (pnputil asks
    /// for a restart: a file is open on it) stops the session; any other child only needs the device plugged in again.
    /// </summary>
    int DisableChildren()
    {
        // A child Windows would disable only at its next start is not asked again until the device arrives again
        // (pnputil answers "pending restart" meanwhile, every time).
        long arrival = DeviceTree.Arrival(device);
        if (arrival != waitingArrival) { waiting.Clear(); waitingArrival = arrival; }
        foreach (var child in DeviceTree.Children(device))
        {
            if (DeviceTree.Disabled(child) || waiting.Contains(child)) continue;
            if (!journal.Children.Contains(child, StringComparer.OrdinalIgnoreCase)) { journal.Children.Add(child); Save(); }
            int rc = PnpUtil("/disable-device", child);
            if (DeviceTree.Disabled(child)) { log($"disabled: {DeviceTree.Description(child)}"); continue; }
            if (string.Equals(DeviceTree.Class(child), "DiskDrive", StringComparison.OrdinalIgnoreCase))
            {
                Status(Weims.Core.UsbHelperStatus.Failed, "Windows is using a disk on this device. Close what uses it or eject it in Windows first.");
                return DiskInUse;
            }
            log($"still running ({rc}): {DeviceTree.Description(child)}");
            waiting.Add(child);
            replug = true;
        }
        return Ok;
    }

    /// <summary>Holds the device while the forwarder lives, disabling the children Windows makes again when the device re-enumerates.</summary>
    void Hold(DateTime parentStart)
    {
        bool present = DeviceTree.Present(device);
        while (ParentAlive(parentStart))
        {
            bool now = DeviceTree.Present(device);
            if (now != present) { log(now ? "the device is back" : "the device left"); present = now; }
            if (now)
            {
                DisableChildren();
                if (replug && DeviceTree.Started(device) && DeviceTree.Arrival(device) != preparedArrival) { replug = false; Status(Weims.Core.UsbHelperStatus.Ready, "The device is ready."); }
            }
            Thread.Sleep(500);
        }
        log("the forwarder has ended");
    }

    bool ParentAlive(DateTime start)
    {
        try { using var p = Process.GetProcessById(parentPid); return !p.HasExited && p.StartTime == start; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    /// <summary>Puts back what the journal names. True when nothing is left to undo.</summary>
    bool Restore() => RestoreJournal(journalPath, log, s => Status(s, s == Weims.Core.UsbHelperStatus.Done ? "Windows has the device again." : "Putting Windows' drivers back."));

    static bool RestoreJournal(string path, Action<string> log, Action<string>? status = null)
    {
        var j = HelperJournal.Read(path);
        if (j == null) { if (File.Exists(path)) log($"unreadable journal kept: {path}"); return !File.Exists(path); }
        status?.Invoke(Weims.Core.UsbHelperStatus.Restoring);
        bool ok = true;
        // A disk session's journal: the disk it took offline.
        if (j.OfflineDisk >= 0) { ok = Disk.DiskServeSession.Recover(j, log); HelperStore.Write(path, j); }
        if (j.FiltersSet)
        {
            try
            {
                DeviceTree.SetFilters(j.Device, true, j.UpperOriginal);
                DeviceTree.SetFilters(j.Device, false, j.LowerOriginal);
                j.FiltersSet = false; HelperStore.Write(path, j);
                log("filters put back");
                if (DeviceTree.Present(j.Device)) { PnpUtil("/restart-device", j.Device, log); for (int i = 0; i < 40 && !DeviceTree.Started(j.Device); i++) Thread.Sleep(250); }
            }
            catch (IOException e) { ok = false; log("filters not put back: " + e.Message); }
        }
        var left = new List<string>();
        foreach (var child in j.Children)
        {
            if (DeviceTree.Present(child)) { PnpUtil("/enable-device", child, log); if (DeviceTree.Disabled(child)) left.Add(child); }
            // A child that is not present (the device is unplugged, or in the mode macOS switched it to) loses its
            // disabled mark, so that it starts enabled when it appears again: nothing waits for a replug or a repair.
            else if (DeviceTree.MarkedDisabled(child))
            {
                if (DeviceTree.ClearDisabledMark(child)) log($"absent, disabled mark taken off: {DeviceTree.Description(child) ?? "a function"}");
                else left.Add(child);
            }
        }
        j.Children = left; HelperStore.Write(path, j);
        if (left.Count > 0) { log($"{left.Count} function(s) of the device are still disabled"); ok = false; }
        if (ok) { File.Delete(path); status?.Invoke(Weims.Core.UsbHelperStatus.Done); }
        RemoveServiceIfUnused(log);
        return ok;
    }

    /// <summary>Undoes what sessions whose helper has gone left behind, before this one changes anything (device sessions and disk sessions alike).</summary>
    internal static void RecoverStale(Action<string> log)
    {
        foreach (var path in Directory.GetFiles(HelperStore.Folder, "session-*.json"))
        {
            var j = HelperJournal.Read(path);
            if (j != null && j.HelperPid != Environment.ProcessId && Alive(j.HelperPid)) continue;
            log($"recovering what an earlier session left: {Path.GetFileName(path)}");
            RestoreJournal(path, log);
        }
        static bool Alive(int pid) { try { using var p = Process.GetProcessById(pid); return !p.HasExited && p.ProcessName.Equals("Weims.Usb", StringComparison.OrdinalIgnoreCase); } catch (ArgumentException) { return false; } }
    }

    /// <summary>The recovery alone, for Manager's repair: undoes every session whose helper has gone.</summary>
    public static int RecoverAll(Action<string> log)
    {
        bool ok = true;
        foreach (var path in Directory.GetFiles(HelperStore.Folder, "session-*.json"))
        {
            var j = HelperJournal.Read(path);
            if (j != null && j.HelperPid != 0 && IsHelper(j.HelperPid)) continue;
            ok &= RestoreJournal(path, log);
        }
        RemoveServiceIfUnused(log);
        return ok ? Ok : NotRestored;
        static bool IsHelper(int pid) { try { using var p = Process.GetProcessById(pid); return !p.HasExited && p.ProcessName.Equals("Weims.Usb", StringComparison.OrdinalIgnoreCase); } catch (ArgumentException) { return false; } }
    }

    // ---- the driver's service ----

    /// <summary>
    /// The service is this helper's when its ImagePath is our copy; one of another libusb-win32 installation is
    /// left alone, and the session refused. The bundled file must match the pinned hash: the program folder is the
    /// user's own and anyone could have put another file there.
    /// </summary>
    bool ServiceReady(out int code)
    {
        code = Ok;
        bool ours;
        using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + ServiceName))
        {
            ours = key != null && string.Equals(key.GetValue("ImagePath") as string, ImagePath, StringComparison.OrdinalIgnoreCase);
            if (key != null && !ours) { Status(Weims.Core.UsbHelperStatus.Failed, "Another installation of libusb-win32 is on this PC; Weims does not change it."); code = ForeignDriver; return false; }
        }
        if (!File.Exists(SystemCopy) || Sha256(SystemCopy) != DriverSha256)
        {
            // The bytes that are checked are the bytes that are written.
            byte[] bytes = File.Exists(BundledDriver) ? File.ReadAllBytes(BundledDriver) : [];
            if (Convert.ToHexString(SHA256.HashData(bytes)) != DriverSha256)
            { Status(Weims.Core.UsbHelperStatus.Failed, "The bundled driver file is missing or not the expected one. Reinstall Weims Manager."); code = BadDriverFile; return false; }
            File.WriteAllBytes(SystemCopy, bytes);
        }
        if (ours) return true;
        int rc = Run("sc.exe", ["create", ServiceName, "type=", "kernel", "start=", "demand", "binPath=", ImagePath], log);
        if (rc != 0) { Status(Weims.Core.UsbHelperStatus.Failed, $"The driver's service could not be created ({rc})."); code = BadDriverFile; return false; }
        log("libusb0 service created");
        return true;
    }

    /// <summary>Takes the service and the file away once no session has the driver as a device's filter.</summary>
    static void RemoveServiceIfUnused(Action<string> log)
    {
        foreach (var path in Directory.GetFiles(HelperStore.Folder, "session-*.json"))
            if (HelperJournal.Read(path) is { FiltersSet: true }) return;
        bool service;
        using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + ServiceName))
        {
            if (key != null && !string.Equals(key.GetValue("ImagePath") as string, ImagePath, StringComparison.OrdinalIgnoreCase)) return;
            service = key != null;
        }
        if (service) { Run("sc.exe", ["stop", ServiceName], log); Run("sc.exe", ["delete", ServiceName], log); }
        try { if (File.Exists(SystemCopy)) { File.Delete(SystemCopy); log("driver file removed"); } }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log("the driver file stays until the next restart of Windows: " + e.Message); }
    }

    static string Sha256(string path) { using var f = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(f)); }

    void WaitStarted() { for (int i = 0; i < 40 && !DeviceTree.Started(device); i++) Thread.Sleep(250); }
    int PnpUtil(string verb, string id) => PnpUtil(verb, id, log);
    static int PnpUtil(string verb, string id, Action<string> log) => Run("pnputil.exe", [verb, id], log);

    /// <summary>Runs a tool from System32 by its full path; the log gets its exit code and the first line of its output, with serial numbers left out.</summary>
    static int Run(string tool, string[] arguments, Action<string> log)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, tool)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in arguments) info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        var line = string.Join(' ', output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Skip(1).Take(2));
        log($"{tool} {arguments[0]} -> {p.ExitCode}: {Mask(line)}");
        return p.ExitCode;
    }

    /// <summary>An instance ID's last part is the device's serial number (or a port's made-up one): kept out of logs.</summary>
    public static string Mask(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"(USB(STOR)?\\[^\\\s]+\\)\S+", "$1…", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
}
