// SPDX-License-Identifier: GPL-2.0-or-later
using System.Text.Json.Nodes;

namespace Weims.Core;

/// <summary>What the guest's virtual USB disk says it is, and how it is laid out.</summary>
/// <param name="SectorSize">The host disk's logical sector size, which the guest must see too: a partition table the guest writes counts in it.</param>
public sealed record DiskLook(int SectorSize, bool ReadOnly, bool Removable, string Vendor, string Product);

/// <summary>
/// The guest's side of giving a host disk to a VM: a virtual USB disk on the VM's xHCI controller, made while the
/// VM runs, whose blocks come over NBD from the elevated helper's socket. Four steps make it: the NBD block node, the
/// USB storage device (not yet attached, so the guest sees nothing half made), the SCSI disk on it, and attaching it.
/// Two undo it: removing the USB device (the SCSI disk goes with it) and, once QEMU has let go of it, the node,
/// which says goodbye to the helper. A VM given no disk starts and runs exactly as before.
/// </summary>
public static class DiskPorts
{
    /// <summary>The virtual USB disk: usb-bot (bulk-only transport) or usb-uas, both with a scsi-hd on them.</summary>
    public const string Bot = "usb-bot", Uas = "usb-uas";
    /// <summary>
    /// The one the guest is given: usb-bot. In macOS 26 both work, and usb-uas is the faster (through the helper's NBD
    /// socket it wrote 713 and read 751 MiB/s against usb-bot's 324 and 391), but QEMU's usb-uas does not finish its
    /// abort and reset handling (a FIXME in hw/usb/dev-uas.c): with a slow USB stick behind it macOS aborted a command
    /// and QEMU stopped on an assertion in hw/usb/core.c, taking the VM with it (plan section 0.21, G1–G3 and H1).
    /// </summary>
    public static string Kind { get => kind; set => kind = value is Bot or Uas ? value : throw new ArgumentException("kind"); }
    static string kind = Bot;

    public static string Node(int port) => "weims-diskn" + port;
    public static string Device(int port) => "weims-diskd" + port;
    public static string Disk(int port) => "weims-disks" + port;

    /// <summary>The runtime has no virtual USB disk of the kind asked for.</summary>
    public sealed class NotSupportedByRuntime(string message) : IOException(message);

    static void Require(int port)
    {
        if (port < 0 || port >= UsbPorts.Count) throw new ArgumentOutOfRangeException(nameof(port));
    }

    /// <summary>Gives the running VM the disk served at the socket, on the given port (shared with <see cref="UsbPorts"/>).</summary>
    public static async Task Plug(VmConfig c, int port, string socket, DiskLook look, CancellationToken token = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var qmp = await VmService.OpenQmp(c, timeout.Token);
        await PlugNode(qmp, port, NbdNode(socket, look.ReadOnly), look, Kind, timeout.Token);
    }

    /// <summary>The same with any block node (for tests: an image file QEMU opens itself) and either kind of virtual USB disk.</summary>
    public static async Task PlugNode(VmConfig c, int port, JsonObject node, DiskLook look, string kind, CancellationToken token = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var qmp = await VmService.OpenQmp(c, timeout.Token);
        await PlugNode(qmp, port, node, look, kind, timeout.Token);
    }

    /// <summary>The block node reading and writing the helper's disk over NBD.</summary>
    public static JsonObject NbdNode(string socket, bool readOnly) => new()
    {
        ["driver"] = "nbd", ["read-only"] = readOnly,
        ["server"] = new JsonObject { ["type"] = "unix", ["path"] = socket.Replace('\\', '/') },
        ["export"] = "disk",
    };

    /// <summary>Takes the disk away from the running VM and lets go of the helper's socket. Safe to call when nothing is plugged in.</summary>
    public static async Task Unplug(VmConfig c, int port, CancellationToken token = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var qmp = await VmService.OpenQmp(c, timeout.Token);
        await Unplug(qmp, port, timeout.Token);
    }

    /// <summary>The four steps on an open QMP connection; on a failure the steps done are undone.</summary>
    public static Task Plug(QmpClient qmp, int port, string socket, DiskLook look, string kind, CancellationToken token) => PlugNode(qmp, port, NbdNode(socket, look.ReadOnly), look, kind, token);

    public static async Task PlugNode(QmpClient qmp, int port, JsonObject node, DiskLook look, string kind, CancellationToken token)
    {
        Require(port);
        var types = (await qmp.Execute("qom-list-types", new JsonObject { ["abstract"] = false }, token))?.AsArray().Select(t => t?["name"]?.GetValue<string>()).ToHashSet() ?? [];
        if (!types.Contains(kind) || !types.Contains("scsi-hd"))
            throw new NotSupportedByRuntime(Text.Get("运行组件不支持虚拟 USB 磁盘。", "The runtime has no virtual USB disk.", "このランタイムは仮想 USB ディスクに対応していません。") + $" ({kind})");
        node = (JsonObject)node.DeepClone();
        node["node-name"] = Node(port);
        await qmp.Execute("blockdev-add", node, token);
        try
        {
            await qmp.Execute("device_add", new JsonObject { ["driver"] = kind, ["id"] = Device(port), ["bus"] = "xhci.0", ["attached"] = false }, token);
            await qmp.Execute("device_add", new JsonObject
            {
                ["driver"] = "scsi-hd", ["id"] = Disk(port), ["bus"] = Device(port) + ".0", ["drive"] = Node(port),
                ["logical_block_size"] = look.SectorSize, ["physical_block_size"] = look.SectorSize, ["removable"] = look.Removable,
                ["vendor"] = Clip(look.Vendor, 8, "Weims"), ["product"] = Clip(look.Product, 16, "USB disk"),
            }, token);
            await qmp.Execute("qom-set", new JsonObject { ["path"] = "/machine/peripheral/" + Device(port), ["property"] = "attached", ["value"] = true }, token);
        }
        catch
        {
            // Do not leave half a disk in the VM, nor the helper's socket open in QEMU.
            try { await Unplug(qmp, port, CancellationToken.None); } catch (IOException) { }
            throw;
        }
    }

    public static async Task Unplug(QmpClient qmp, int port, CancellationToken token)
    {
        Require(port);
        try { await qmp.Execute("device_del", new JsonObject { ["id"] = Device(port) }, token); }
        catch (IOException) { /* not there */ }
        // The device goes a moment after it is asked to; the node is in use until then.
        for (int i = 0; i < 50; i++)
        {
            if (!await Has(qmp, Device(port), token)) break;
            await Task.Delay(100, token);
        }
        for (int i = 0; i < 30; i++)
        {
            try { await qmp.Execute("blockdev-del", new JsonObject { ["node-name"] = Node(port) }, token); return; }
            catch (IOException e) when (e.Message.Contains("in use", StringComparison.OrdinalIgnoreCase)) { await Task.Delay(200, token); }
            catch (IOException) { return; } // no such node
        }
        throw new IOException(Text.Get("磁盘仍被虚拟机占用。", "The disk is still in use by the VM.", "ディスクはまだ VM で使用中です。"));
    }

    /// <summary>Whether the VM has the disk's USB device now.</summary>
    public static async Task<bool> Has(QmpClient qmp, string device, CancellationToken token) =>
        (await qmp.Execute("qom-list", new JsonObject { ["path"] = "/machine/peripheral" }, token))?.AsArray().Any(item => item?["name"]?.GetValue<string>() == device) == true;

    /// <summary>A SCSI inquiry field: printable ASCII, at most the field's length.</summary>
    static string Clip(string text, int length, string fallback)
    {
        var clean = new string([.. text.Where(ch => ch is >= ' ' and <= '~')]).Trim();
        if (clean.Length == 0) clean = fallback;
        return clean.Length > length ? clean[..length].TrimEnd() : clean;
    }
}
