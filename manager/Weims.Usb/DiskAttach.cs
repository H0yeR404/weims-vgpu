// SPDX-License-Identifier: GPL-2.0-or-later
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Weims.Core;
using Weims.Usb.Disk;
using Weims.Usb.Driver;

namespace Weims.Usb;

/// <summary>
/// Gives the disk of one host USB device to one running VM, without an administrator's rights: has the elevated
/// helper (<see cref="DiskServeSession"/>) make Windows let go of the disk and serve it over NBD, plugs a virtual USB
/// disk reading from that into the VM, and watches until the user gives it back, the helper ends (the VM stopped, the
/// disk was unplugged) or the device goes. Then the virtual disk is taken out, which ends the helper, and Windows has
/// the disk again. Its state is the same file a forwarder writes (<see cref="UsbSessions"/>), with the mode "disk".
/// </summary>
public sealed class DiskAttach(VmConfig vm, string device, int port, bool readOnly)
{
    readonly string statePath = UsbSessions.StatePath(vm, port), stopPath = UsbSessions.StopPath(vm, port);
    readonly string logPath = Path.Combine(Integration.StateDirectory(vm), $"usb-{port}.log");
    readonly object gate = new();
    UsbSessionState state = new(port, device, "", "", Environment.ProcessId, UsbSessionState.Starting, "", "", DateTime.UtcNow, UsbSessionState.ModeDisk);

    void Log(string message)
    {
        try { lock (gate) File.AppendAllText(logPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {DriverSession.Mask(message)}{Environment.NewLine}"); } catch (IOException) { }
    }

    void Write(string s, string reason = "", string message = "")
    {
        lock (gate)
        {
            bool changed = state.State != s || state.Reason != reason;
            state = state with { State = s, Reason = reason, Message = message, Updated = DateTime.UtcNow };
            try { File.WriteAllText(statePath + ".new", JsonSerializer.Serialize(state)); File.Move(statePath + ".new", statePath, true); } catch (IOException) { }
            if (changed) Log($"state {s}{(reason == "" ? "" : " (" + reason + ")")}{(message == "" ? "" : ": " + message)}");
        }
    }

    static bool Ended(Process helper, out int code)
    {
        code = 0;
        try { if (!helper.HasExited) return false; code = helper.ExitCode; return true; }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { code = -1; return true; }
    }

    public async Task<int> Run()
    {
        try { File.WriteAllText(logPath, ""); } catch (IOException) { }
        var listed = UsbHost.List().FirstOrDefault(d => string.Equals(d.InstanceId, device, StringComparison.OrdinalIgnoreCase));
        state = state with { Ids = listed?.Ids ?? "", Name = listed?.Name ?? "" };
        if (listed == null) { Write(UsbSessionState.Failed, UsbSessionState.Unplugged); return 1; }
        if (listed.DiskRefusal is { } why) { Write(UsbSessionState.Failed, UsbSessionState.Refused, why); return 1; }
        // What can be told without an administrator is told before the prompt: no prompt for a disk that cannot be given.
        var inventory = DiskTarget.Read();
        var choice = DiskTarget.Choose(device, inventory);
        if (!choice.Ok) { Write(UsbSessionState.Failed, choice.Reason, choice.Message); return 1; }
        if (VmFilesOn(choice) is { } file) { Write(UsbSessionState.Failed, UsbSessionState.VmFiles, "The VM's own files are on this disk: " + file); return 1; }
        var disk = choice.Disk!;
        Log($"disk {disk.Number}: {disk.Vendor} {disk.Product}, {disk.Size >> 20} MiB, {disk.SectorSize}-byte sectors, {choice.Volumes.Count} volume(s)");
        Write(UsbSessionState.Starting);
        File.Delete(stopPath);
        using var stop = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                if (File.Exists(stopPath)) { stop.Cancel(); break; }
                lock (gate) if (state.State is not (UsbSessionState.Ended or UsbSessionState.Failed)) Write(state.State, state.Reason, state.Message);
                try { await Task.Delay(TimeSpan.FromSeconds(2), stop.Token); } catch (OperationCanceledException) { }
            }
        });

        Process? helper;
        var started = DateTime.UtcNow;
        try
        {
            var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
            foreach (var a in new[] { "disk-serve", "--device", device, "--parent", Environment.ProcessId.ToString() }) info.ArgumentList.Add(a);
            if (readOnly) info.ArgumentList.Add("--read-only");
            helper = Process.Start(info);
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { Write(UsbSessionState.Failed, UsbSessionState.Declined); return 1; }
        if (helper == null) { Write(UsbSessionState.Failed, UsbSessionState.Error, "the helper did not start"); return 1; }
        Write(UsbSessionState.Preparing);
        try
        {
            // The helper says it is ready once the disk is Windows' no more and the socket listens.
            while (true)
            {
                if (stop.IsCancellationRequested) { await Finish(helper, false, UsbSessionState.Detached); return 0; }
                if (Ended(helper, out int code)) { Write(UsbSessionState.Failed, ReasonOf(code), UsbSessions.HelperStatus(device)?.Message ?? $"helper exit {code}"); return 1; }
                if (UsbSessions.HelperStatus(device) is { State: UsbHelperStatus.Ready } s && s.Updated >= started.AddSeconds(-1)) break;
                await Task.Delay(200);
            }
            try
            {
                // A session process that was ended by force left its virtual disk in the VM; this port is free now, so it goes.
                await DiskPorts.Unplug(vm, port, stop.Token);
                await DiskPorts.Plug(vm, port, UsbSessions.HelperSocketPath(device), new DiskLook(disk.SectorSize, readOnly, disk.RemovableMedia, disk.Vendor, disk.Product), stop.Token);
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or OperationCanceledException)
            {
                string reason = e is DiskPorts.NotSupportedByRuntime ? UsbSessionState.NoDiskSupport : stop.IsCancellationRequested ? UsbSessionState.Detached : (await VmService.State(vm)).Running ? UsbSessionState.Error : UsbSessionState.VmEnded;
                await Finish(helper, true, reason, e.Message);
                return 1;
            }
            Write(UsbSessionState.Connected);
            Log($"given to the VM as {DiskPorts.Kind} on port {port}{(readOnly ? ", read-only" : "")}");
            string end;
            while (true)
            {
                if (stop.IsCancellationRequested) { end = UsbSessionState.Detached; break; }
                if (Ended(helper, out int code))
                {
                    // The helper ends when QEMU lets go of the disk (the VM stopped) or the disk is gone.
                    end = code == DiskServeSession.Gone ? UsbSessionState.Unplugged : code == DiskServeSession.NotRestored ? UsbSessionState.NotRestored
                        : !(await VmService.State(vm)).Running ? UsbSessionState.VmEnded : code == 0 ? UsbSessionState.Detached
                        // Serving, the helper ends with one of its own codes; any other is a process that was stopped.
                        : code is DiskServeSession.Refused or DiskServeSession.DiskInUse ? ReasonOf(code) : UsbSessionState.HelperEnded;
                    break;
                }
                if (!DeviceTree.Present(device)) { end = UsbSessionState.Unplugged; break; }
                try { await Task.Delay(500, stop.Token); } catch (OperationCanceledException) { }
            }
            await Finish(helper, true, end);
            return 0;
        }
        finally { stop.Cancel(); }
    }

    /// <summary>Takes the virtual disk out of the VM (which ends the helper's serving), waits for the helper to give the disk back, and writes the end.</summary>
    async Task Finish(Process helper, bool plugged, string reason, string message = "")
    {
        if (plugged)
        {
            try { using var t = new CancellationTokenSource(TimeSpan.FromSeconds(15)); await DiskPorts.Unplug(vm, port, t.Token); }
            catch (Exception e) when (e is IOException or OperationCanceledException or InvalidOperationException) { Log("the virtual disk was not taken out: " + e.Message); }
        }
        // Without a client the helper also ends when this process does; waiting lets the state say how it ended.
        for (int i = 0; i < 300 && !Ended(helper, out _); i++) await Task.Delay(100);
        if (Ended(helper, out int code) && code == DiskServeSession.NotRestored) reason = UsbSessionState.NotRestored;
        if (message == "" && reason is UsbSessionState.HelperEnded or UsbSessionState.Error && Ended(helper, out int exit)) message = $"the helper ended with {exit}";
        Write(reason is UsbSessionState.Detached or UsbSessionState.VmEnded or UsbSessionState.Unplugged ? UsbSessionState.Ended : UsbSessionState.Failed, reason, message);
    }

    /// <summary>A file the VM needs that lies on a volume of the disk (its configuration, its disks, the runtime), or null.</summary>
    string? VmFilesOn(DiskChoice choice)
    {
        var volumes = choice.Volumes.Select(v => v.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var paths = new List<string> { vm.ConfigPath, vm.DirectoryPath, vm.Disk, AppContext.BaseDirectory };
        if (vm.Data["base_disk"]?.GetValue<string>() is { Length: > 0 } base_) paths.Add(base_);
        if (VmService.Runtime(vm)?["executable"]?.GetValue<string>() is { Length: > 0 } qemu) paths.Add(qemu);
        foreach (var p in paths.Where(p => !string.IsNullOrWhiteSpace(p)))
            if (DiskTarget.VolumeOf(Path.GetFullPath(p)) is { } v && volumes.Contains(v)) return p;
        return null;
    }

    static string ReasonOf(int helperExit) => helperExit switch
    {
        DiskServeSession.Refused => UsbSessionState.Refused,
        DiskServeSession.DiskInUse => UsbSessionState.DiskInUse,
        DiskServeSession.NoMedium => UsbSessionState.NoMedium,
        DiskServeSession.SeveralDisks => UsbSessionState.SeveralDisks,
        DiskServeSession.SystemDisk => UsbSessionState.SystemDisk,
        DiskServeSession.Gone => UsbSessionState.Unplugged,
        DiskServeSession.NotRestored => UsbSessionState.NotRestored,
        _ => UsbSessionState.Error,
    };
}
