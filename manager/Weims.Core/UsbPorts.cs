// SPDX-License-Identifier: GPL-2.0-or-later
using System.Text.Json.Nodes;

namespace Weims.Core;

/// <summary>
/// The guest's side of USB passthrough: a port on the VM's xHCI controller that a host device is given through.
/// A port is QEMU's <c>usb-redir</c> device with a Unix domain socket behind it, to which Weims.Usb connects
/// and speaks the usbredir protocol for the device. The guest sees nothing on the port until a device is
/// announced there, and sees an unplug when the device leaves or the connection closes.
///
/// Ports are made while the VM runs, and only when a device is given: a VM that is given none starts and runs
/// exactly as before. The socket is a file in the folder QMP's is in, for the reason given at
/// <see cref="QmpEndpoint"/>: a listener on loopback TCP could be reached from inside the guest.
/// </summary>
public static class UsbPorts
{
    /// <summary>
    /// Upstream's limit. The controller has seven ports and the keyboard and the pointer hold two; when a device
    /// takes the last free one QEMU puts a full-speed hub there first, behind which a high-speed device cannot
    /// run. Four leaves one for the Guest Tools install disk.
    /// </summary>
    public const int Count = 4;
    public static string Chardev(int port) => "weims-usbr" + port;
    public static string Device(int port) => "weims-usbd" + port;
    /// <summary>The socket of a port of the VM started under <paramref name="runName"/>, which is new at every start.</summary>
    public static string Socket(string runName, int port) => QmpEndpoint.PathFor(runName + "-usb" + port);

    // The second controller is only on Windows vmapple. Ports 6 and 7
    // are reserved for the touchpad and media keys, even when disabled.
    public static JsonObject Address(VmConfig vm, JsonObject device, int? port = null)
    {
        if (port is int index) Require(index);
        device["bus"] = vm.IsArm64 ? "weims.0" : "xhci.0";
        if (vm.IsArm64) device["port"] = ((port ?? Count) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return device;
    }

    static void Require(int port)
    {
        if (port < 0 || port >= Count) throw new ArgumentOutOfRangeException(nameof(port), Text.Get($"USB 口编号应在 0–{Count - 1} 之间。", $"The USB port number must be between 0 and {Count - 1}.", $"USB ポート番号は 0～{Count - 1} の範囲で指定してください。"));
    }

    static async Task<bool> Has(QmpClient qmp, string command, JsonObject? arguments, string key, string value, CancellationToken token) =>
        (await qmp.Execute(command, arguments, token))?.AsArray().Any(item => item?[key]?.GetValue<string>() == value) == true;

    /// <summary>
    /// Makes the port where the running VM does not have it yet, and returns its socket. The runtime must have
    /// QEMU's usb-redir device (<see cref="EngineSettings.SupportsUsbRedir"/>).
    /// </summary>
    public static async Task<string> Open(VmConfig c, int port, CancellationToken token = default)
    {
        Require(port);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(8));
        using var qmp = await VmService.OpenQmp(c, timeout.Token);
        var runtime = VmService.Runtime(c)!;
        var run = c.IsArm64 ? $"{Integration.VmKey(c)}-{runtime["pid"]}-{runtime["started_utc"]}" : VmService.RuntimeName(c, runtime);
        string socket = Socket(run, port);
        bool listening = await Has(qmp, "query-chardev", null, "label", Chardev(port), timeout.Token);
        if (!listening)
        {
            // A file a QEMU that was ended by force left under this name would keep the new one from listening.
            QmpEndpoint.Prepare(socket, socket);
            await qmp.Execute("chardev-add", new JsonObject
            {
                ["id"] = Chardev(port),
                ["backend"] = new JsonObject
                {
                    ["type"] = "socket",
                    ["data"] = new JsonObject
                    {
                        ["addr"] = new JsonObject { ["type"] = "unix", ["data"] = new JsonObject { ["path"] = socket.Replace('\\', '/') } },
                        ["server"] = true, ["wait"] = false
                    }
                }
            }, timeout.Token);
        }
        if (!await Has(qmp, "qom-list", new JsonObject { ["path"] = "/machine/peripheral" }, "name", Device(port), timeout.Token))
        {
            try { await qmp.Execute("device_add", Address(c, new JsonObject { ["driver"] = "usb-redir", ["id"] = Device(port), ["chardev"] = Chardev(port) }, port), timeout.Token); }
            catch (IOException)
            {
                // Do not leave a socket nobody serves behind.
                if (!listening) try { await qmp.Execute("chardev-remove", new JsonObject { ["id"] = Chardev(port) }, timeout.Token); } catch (IOException) { }
                throw;
            }
        }
        return socket;
    }

    /// <summary>
    /// Removes the port: the guest sees an unplug where a device was on it. Safe to call for a port that is not there.
    /// The device goes away a moment after QEMU is asked, so removing its socket is retried briefly.
    /// </summary>
    public static async Task Close(VmConfig c, int port, CancellationToken token = default)
    {
        Require(port);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(8));
        using var qmp = await VmService.OpenQmp(c, timeout.Token);
        try { await qmp.Execute("device_del", new JsonObject { ["id"] = Device(port) }, timeout.Token); }
        catch (IOException) { /* no such device */ }
        for (int i = 0; i < 20; i++)
        {
            if (!await Has(qmp, "query-chardev", null, "label", Chardev(port), timeout.Token)) return;
            try { await qmp.Execute("chardev-remove", new JsonObject { ["id"] = Chardev(port) }, timeout.Token); return; }
            catch (IOException) { await Task.Delay(200, timeout.Token); } // still held by the device that is going away
        }
        throw new IOException(Text.Get("USB 口仍被虚拟机占用。", "The USB port is still in use by the VM.", "USB ポートはまだ VM で使用中です。"));
    }

    /// <summary>The ports the running VM has now.</summary>
    public static async Task<IReadOnlyList<int>> Opened(VmConfig c, CancellationToken token = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(8));
        using var qmp = await VmService.OpenQmp(c, timeout.Token);
        var names = (await qmp.Execute("qom-list", new JsonObject { ["path"] = "/machine/peripheral" }, timeout.Token))?.AsArray().Select(item => item?["name"]?.GetValue<string>()).ToHashSet() ?? [];
        return [.. Enumerable.Range(0, Count).Where(port => names.Contains(Device(port)))];
    }
}
