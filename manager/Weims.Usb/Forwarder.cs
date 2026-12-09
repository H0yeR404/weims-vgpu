// SPDX-License-Identifier: GPL-2.0-or-later
using System.ComponentModel;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text.Json;
using Weims.Core;
using Weims.Usb.Devices;
using Weims.Usb.Driver;
using Weims.Usb.Redir;

namespace Weims.Usb;

/// <summary>
/// Gives one host USB device to one running VM, without an administrator's rights: has the elevated helper
/// (DriverSession) put libusb0 under the device, makes a usb-redir port in the VM, and carries the guest's
/// requests to the device until the user detaches it, the VM ends or the device is gone. A device that leaves and
/// comes back within a while (an iPhone switching its mode, a replug) is given to the guest again on the same port.
/// Its state is a file beside the VM's configuration (UsbSessions), which Manager and the CLI read.
/// </summary>
public sealed class Forwarder(VmConfig vm, string device, int port)
{
    /// <summary>How long a device that left may take to come back before the session ends.</summary>
    static readonly TimeSpan ComeBack = TimeSpan.FromSeconds(20);

    readonly string statePath = UsbSessions.StatePath(vm, port), stopPath = UsbSessions.StopPath(vm, port);
    readonly string logPath = Path.Combine(Integration.StateDirectory(vm), $"usb-{port}.log");
    readonly object gate = new();
    UsbSessionState state = new(port, device, "", "", Environment.ProcessId, UsbSessionState.Starting, "", "", DateTime.UtcNow);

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

    /// <summary>Whether the helper has ended, and how: an exit code Windows does not let this process read counts as an error.</summary>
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
        if (listed.Refusal is { } why) { Write(UsbSessionState.Failed, UsbSessionState.Refused, why); return 1; }
        Write(UsbSessionState.Starting);
        File.Delete(stopPath);
        using var stop = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            // The stop file, and a heartbeat: the state is written again every two seconds while the forwarder lives.
            while (!stop.IsCancellationRequested)
            {
                if (File.Exists(stopPath)) { stop.Cancel(); break; }
                lock (gate) if (state.State is not (UsbSessionState.Ended or UsbSessionState.Failed)) Write(state.State, state.Reason, state.Message);
                try { await Task.Delay(TimeSpan.FromSeconds(2), stop.Token); } catch (OperationCanceledException) { }
            }
        });

        Process? helper;
        try
        {
            var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
            foreach (var a in new[] { "driver", "--device", device, "--parent", Environment.ProcessId.ToString() }) info.ArgumentList.Add(a);
            helper = Process.Start(info);
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { Write(UsbSessionState.Failed, UsbSessionState.Declined); return 1; }
        if (helper == null) { Write(UsbSessionState.Failed, UsbSessionState.Error, "the helper did not start"); return 1; }
        Write(UsbSessionState.Preparing);

        try
        {
            if (await Ready(helper, stop.Token) is not { } first) return 1;
            return await Forward(first, helper, stop);
        }
        finally { stop.Cancel(); }
    }

    /// <summary>Waits until the helper has put libusb0 under the device and the device is there through it; null when the session ends first.</summary>
    async Task<string?> Ready(Process helper, CancellationToken stop)
    {
        while (true)
        {
            if (stop.IsCancellationRequested) { Write(UsbSessionState.Ended, UsbSessionState.Detached); return null; }
            if (Ended(helper, out int code)) { Write(UsbSessionState.Failed, ReasonOf(code), UsbSessions.HelperStatus(device)?.Message ?? $"helper exit {code}"); return null; }
            var status = UsbSessions.HelperStatus(device);
            if (status?.State == UsbHelperStatus.Replug && state.State != UsbSessionState.Replug) Write(UsbSessionState.Replug);
            if (status?.State is UsbHelperStatus.Ready or UsbHelperStatus.Replug && DeviceTree.Present(device) && Libusb0.PathOf(device) is { } path) return path;
            try { await Task.Delay(300, stop); } catch (OperationCanceledException) { }
        }
    }

    async Task<int> Forward(string first, Process helper, CancellationTokenSource stop)
    {
        string socketPath;
        try { socketPath = await UsbPorts.Open(vm, port, stop.Token); }
        catch (Exception e) when (e is IOException or InvalidOperationException or OperationCanceledException)
        {
            bool missing = e.Message.Contains("usb-redir", StringComparison.OrdinalIgnoreCase);
            Write(UsbSessionState.Failed, stop.IsCancellationRequested ? UsbSessionState.Detached : missing ? UsbSessionState.NoRedirection : UsbSessionState.VmEnded, e.Message);
            return 1;
        }
        string reason = UsbSessionState.Detached;
        try
        {
            var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), stop.Token);
            await using var link = await RedirLink.Open(new NetworkStream(socket, ownsSocket: true), "Weims USB", stop.Token);
            var host = new RedirHost(link, m => Log("host: " + m));
            host.Rejected += () => Log("QEMU refused the device");
            var running = host.Run(stop.Token);
            string? path = first;
            for (int round = 1; !stop.IsCancellationRequested && !running.IsCompleted; round++)
            {
                if (path == null)
                {
                    // Gone: back within a while (a mode switch, a replug), or the session ends.
                    var since = Stopwatch.StartNew();
                    while (path == null && since.Elapsed < ComeBack && !stop.IsCancellationRequested && !running.IsCompleted && !Ended(helper, out _))
                    {
                        await Task.Delay(100).ConfigureAwait(false);
                        if (DeviceTree.Present(device)) path = Libusb0.PathOf(device);
                    }
                    if (path == null) { if (!stop.IsCancellationRequested && !running.IsCompleted) reason = Ended(helper, out int code) ? ReasonOf(code) : UsbSessionState.Unplugged; break; }
                    Log($"round {round}: back after {since.ElapsedMilliseconds} ms");
                }
                Libusb0Device opened;
                try
                {
                    byte configuration;
                    using (var probe = Libusb0.Open(path)) configuration = probe.GetConfiguration();
                    opened = new Libusb0Device(path, configuration, device, Log);
                }
                catch (Exception e) when (e is IOException or Win32Exception) { Log($"round {round}: not open yet: {e.Message}"); path = null; await Task.Delay(300).ConfigureAwait(false); continue; }
                var d = opened.DeviceDescriptor.Span;
                Log($"round {round}: {state.Ids} speed {opened.Speed}, USB {d[3]:x}.{d[2]:x2}, {d[17]} configuration(s)");
                host.Attach(opened);
                Write(UsbSessionState.Connected);
                await Task.WhenAny(opened.Gone, running, Task.Delay(Timeout.Infinite, stop.Token).ContinueWith(_ => { }, TaskScheduler.Default)).ConfigureAwait(false);
                host.Detach(opened);
                await opened.DisposeAsync().ConfigureAwait(false);
                path = null;
                if (!stop.IsCancellationRequested && !running.IsCompleted) { Write(UsbSessionState.Preparing); Log($"round {round}: the device has gone"); }
            }
            if (running.IsCompleted && !stop.IsCancellationRequested) reason = UsbSessionState.VmEnded;
            stop.Cancel();
            try { await running.ConfigureAwait(false); } catch (OperationCanceledException) { }
        }
        catch (Exception e) when (e is IOException or SocketException or InvalidDataException) { reason = stop.IsCancellationRequested ? UsbSessionState.Detached : UsbSessionState.VmEnded; Log(e.Message); }
        finally
        {
            try { using var t = new CancellationTokenSource(TimeSpan.FromSeconds(10)); await UsbPorts.Close(vm, port, t.Token); }
            catch (Exception e) when (e is IOException or OperationCanceledException or InvalidOperationException) { Log("the guest port was not closed: " + e.Message); }
        }
        Write(UsbSessionState.Ended, reason);
        return 0;
    }

    static string ReasonOf(int helperExit) => helperExit switch
    {
        DriverSession.Refused => UsbSessionState.Refused,
        DriverSession.ForeignDriver => UsbSessionState.ForeignDriver,
        DriverSession.BadDriverFile => UsbSessionState.BadDriver,
        DriverSession.DiskInUse => UsbSessionState.DiskInUse,
        DriverSession.NotRestored => UsbSessionState.NotRestored,
        _ => UsbSessionState.Error,
    };
}
