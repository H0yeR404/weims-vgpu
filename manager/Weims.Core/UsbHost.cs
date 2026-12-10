// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Weims.Core;

/// <summary>
/// A USB device plugged into this computer, as Windows' device tree describes it. Reading this opens no device
/// and sends none a request.
/// </summary>
/// <param name="InstanceId">Windows' name for this device in this port, or in any port where the device has a serial number.</param>
/// <param name="Name">What the device calls itself, or else what Windows calls it.</param>
/// <param name="Service">The driver Windows runs the device with.</param>
/// <param name="Location">The chain of ports from the controller down to the device, which stays the same while it stays in its port.</param>
/// <param name="Classes">Windows' device classes of the device and of everything below it in the tree.</param>
/// <param name="InterfaceClasses">The USB class codes of the device and its interfaces.</param>
/// <param name="HasSerial">Whether the instance name carries the device's own serial number rather than one Windows made up for the port.</param>
/// <param name="Removable">Whether Windows takes the device for one that can be unplugged; a laptop's built-in camera is not.</param>
public sealed record HostUsbDevice(string InstanceId, ushort Vendor, ushort Product, string Name, string Manufacturer, string Service,
    string Location, IReadOnlyList<string> Classes, IReadOnlyList<byte> InterfaceClasses, bool HasSerial, bool Removable)
{
    public string Ids => $"{Vendor:x4}:{Product:x4}";
    /// <summary>An iPhone, iPad or iPod: Apple's vendor ID with a product ID of the range usbmuxd knows them by.</summary>
    public bool AppleMobile => Vendor == 0x05ac && (Product is >= 0x1290 and <= 0x12af || Product is >= 0x1901 and <= 0x1905 || Product == 0x8600);
    bool Has(string windowsClass) => Classes.Contains(windowsClass, StringComparer.OrdinalIgnoreCase);

    /// <summary>What the device is, for the list.</summary>
    public string Kind =>
        AppleMobile ? Text.Get("苹果移动设备", "Apple mobile device", "Apple モバイルデバイス")
        : IsHub ? Text.Get("集线器", "Hub", "ハブ")
        : Has("Keyboard") || Has("Mouse") ? Text.Get("键盘或鼠标", "Keyboard or mouse", "キーボードまたはマウス")
        : Has("Bluetooth") || InterfaceClasses.Contains((byte)0xe0) ? Text.Get("蓝牙或无线适配器", "Bluetooth or wireless adapter", "Bluetooth またはワイヤレスアダプター")
        : IsStorage ? Text.Get("存储设备", "Storage", "ストレージ")
        : Has("WPD") || InterfaceClasses.Contains((byte)0x06) ? Text.Get("手机或相机", "Phone or camera", "スマートフォンまたはカメラ")
        : InterfaceClasses.Contains((byte)0x0e) || Has("Camera") || Has("Image") ? Text.Get("摄像头", "Camera", "Web カメラ")
        : InterfaceClasses.Contains((byte)0x01) ? Text.Get("音频设备", "Audio", "オーディオデバイス")
        : InterfaceClasses.Contains((byte)0x07) ? Text.Get("打印机", "Printer", "プリンター")
        : InterfaceClasses.Contains((byte)0x0b) ? Text.Get("智能卡读卡器", "Smart card reader", "スマートカードリーダー")
        : InterfaceClasses.Contains((byte)0x02) || InterfaceClasses.Contains((byte)0x0a) || Has("Net") || Has("Ports") ? Text.Get("通信设备", "Communications", "通信デバイス")
        : InterfaceClasses.Contains((byte)0x03) ? Text.Get("输入设备", "Input device", "入力デバイス")
        : Text.Get("其他设备", "Other device", "その他のデバイス");

    public bool IsHub => InterfaceClasses.Contains((byte)0x09) || Service.StartsWith("usbhub", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Why this device is not given to a VM as itself (USB forwarding), or null where it may be: a hub carries other
    /// devices, and without the keyboard, the pointer or the Bluetooth adapter the user may be left unable to work this
    /// computer. A UAS disk can be given only as a disk (<see cref="DiskRefusal"/>).
    /// </summary>
    public string? Refusal =>
        IsHub ? Text.Get("集线器不能交给虚拟机：它下面还接着别的设备。", "A hub cannot be given to a VM: other devices hang off it.", "ハブは VM に渡せません。ほかのデバイスがつながっています。")
        : Has("Keyboard") || Has("Mouse") ? Text.Get("键盘和鼠标不能交给虚拟机，否则可能无法操作这台电脑。", "A keyboard or mouse cannot be given to a VM: this computer might be left without one.", "キーボードやマウスは VM に渡せません。このコンピューターを操作できなくなるおそれがあります。")
        : !AppleMobile && (Has("Bluetooth") || InterfaceClasses.Contains((byte)0xe0)) ? Text.Get("蓝牙适配器不能交给虚拟机：这台电脑的蓝牙键盘、鼠标会断开。", "A Bluetooth adapter cannot be given to a VM: this computer's Bluetooth keyboard and mouse would drop.", "Bluetooth アダプターは VM に渡せません。このコンピューターの Bluetooth キーボードやマウスが切断されます。")
        // macOS asks a UAS disk for bulk streams, which QEMU's usb-redir does not carry: it would turn the device away.
        : Uas ? Text.Get("USB 3 高速硬盘（UAS）只能作为磁盘交给虚拟机。", "A USB 3 disk that uses UAS can be given to a VM only as a disk.", "UAS を使う USB 3 ディスクは、ディスクとしてのみ VM に渡せます。")
        : null;

    /// <summary>A disk that Windows runs with its USB Attached SCSI driver.</summary>
    public bool Uas => Service.Equals("UASPStor", StringComparison.OrdinalIgnoreCase);
    /// <summary>A mass storage device: a stick, a disk enclosure, a card reader.</summary>
    public bool IsStorage => InterfaceClasses.Contains((byte)0x08) || Has("DiskDrive");

    /// <summary>
    /// Why this device is not given to a VM as a disk (its disk served by Windows' own driver, the guest given a
    /// virtual USB disk), or null where it may be. Only storage devices are; whether the disk itself may be given
    /// (not Windows' own, a medium in) the elevated helper decides when it is asked.
    /// </summary>
    public string? DiskRefusal =>
        IsHub || Has("Keyboard") || Has("Mouse") ? Refusal
        : !IsStorage ? Text.Get("只有存储设备可以作为磁盘交给虚拟机。", "Only a storage device can be given to a VM as a disk.", "ディスクとして VM に渡せるのはストレージデバイスだけです。")
        : null;

    public bool CanBeDisk => DiskRefusal == null;
    public bool CanBeUsb => Refusal == null;
    /// <summary>Whether the device can be given at all, one way or the other.</summary>
    public bool Offered => CanBeDisk || CanBeUsb;
    /// <summary>How the device is given unless the user chooses: a storage device as a disk, anything else as itself.</summary>
    public string DefaultMode => CanBeDisk ? UsbSessionState.ModeDisk : UsbSessionState.ModeUsb;
    /// <summary>Why the device is not given the way named (<see cref="UsbSessionState.ModeDisk"/> or <see cref="UsbSessionState.ModeUsb"/>), or null.</summary>
    public string? RefusalFor(string mode) => mode == UsbSessionState.ModeDisk ? DiskRefusal : Refusal;
    /// <summary>Why the device is not offered at all, or null: what the list shows beside a device nobody can give.</summary>
    public string? NotOffered => Offered ? null : Refusal ?? DiskRefusal;
}

public static partial class UsbHost
{
    /// <summary>The USB devices present, hubs and all; interfaces of a device are not listed on their own.</summary>
    public static IReadOnlyList<HostUsbDevice> List()
    {
        var devices = new List<HostUsbDevice>();
        foreach (var id in InstanceIds("USB"))
        {
            // A device, not one of its interfaces (…&MI_00) nor a root hub.
            var match = DeviceId().Match(id);
            if (!match.Success || CM_Locate_DevNodeW(out uint node, id, 0) != 0) continue;
            var classes = new List<string>();
            var interfaces = new SortedSet<byte>();
            string service = Read(node, Service) ?? "";
            // Below a hub are other devices, which are listed themselves; below any other device are its own interfaces and functions.
            if (service.StartsWith("usbhub", StringComparison.OrdinalIgnoreCase)) { classes.Add(Read(node, Class) ?? "USB"); interfaces.Add(0x09); }
            else Collect(node, classes, interfaces, 0);
            string name = Read(node, BusReportedDeviceDesc) is { Length: > 0 } own ? own : Read(node, FriendlyName) is { Length: > 0 } friendly ? friendly : Read(node, DeviceDesc) ?? id;
            devices.Add(new(id, Convert.ToUInt16(match.Groups[1].Value, 16), Convert.ToUInt16(match.Groups[2].Value, 16), name.Trim(),
                (Read(node, Manufacturer) ?? "").Trim(), service, Strings(node, LocationPaths).FirstOrDefault() ?? "",
                [.. classes.Distinct(StringComparer.OrdinalIgnoreCase)], [.. interfaces],
                // Windows makes up an instance name with ampersands in it where the device has no serial number of its own.
                !match.Groups[3].Value.Contains('&'), (Number(node, Capabilities) & 0x4) != 0));
        }
        return devices;
    }

    [GeneratedRegex(@"^USB\\VID_([0-9A-F]{4})&PID_([0-9A-F]{4})\\([^\\]+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DeviceId();
    [GeneratedRegex(@"^USB\\(?:Dev)?Class_([0-9A-F]{2})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ClassId();

    static void Collect(uint node, List<string> classes, SortedSet<byte> interfaces, int depth)
    {
        if (Read(node, Class) is { Length: > 0 } c) classes.Add(c);
        // The device's own compatible IDs name its class, or say it is composite; then its interfaces, one level down, name theirs.
        if (depth <= 1)
            foreach (var compatible in Strings(node, CompatibleIds))
                if (ClassId().Match(compatible) is { Success: true } m && Convert.ToByte(m.Groups[1].Value, 16) is var code && (code != 0 || depth == 1)) interfaces.Add(code);
        if (depth >= 6 || CM_Get_Child(out uint child, node, 0) != 0) return;
        do Collect(child, classes, interfaces, depth + 1); while (CM_Get_Sibling(out child, child, 0) == 0);
    }

    // ---- Windows' configuration manager ----

    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey(string format, uint id) { public Guid Format = new(format); public uint Id = id; }
    const string Device = "a45c254e-df1c-4efd-8020-67d146a850e0";
    static readonly PropertyKey DeviceDesc = new(Device, 2), CompatibleIds = new(Device, 4), Service = new(Device, 6), Class = new(Device, 9),
        Manufacturer = new(Device, 13), FriendlyName = new(Device, 14), Capabilities = new(Device, 17), LocationPaths = new(Device, 37),
        BusReportedDeviceDesc = new("540b947e-8b40-45bc-a8a2-6a0b894cbda2", 4);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern uint CM_Get_Device_ID_List_SizeW(out uint length, string? filter, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern uint CM_Get_Device_ID_ListW(string? filter, [Out] char[] buffer, uint length, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern uint CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)] static extern uint CM_Get_Child(out uint child, uint node, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)] static extern uint CM_Get_Sibling(out uint sibling, uint node, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)] static extern uint CM_Get_DevNode_PropertyW(uint node, in PropertyKey key, out uint type, [Out] byte[]? buffer, ref uint size, uint flags);

    /// <summary>The instance names of the present devices of one enumerator.</summary>
    static string[] InstanceIds(string enumerator)
    {
        const uint ByEnumerator = 0x1, Present = 0x100, BufferSmall = 0x1a;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            if (CM_Get_Device_ID_List_SizeW(out uint length, enumerator, ByEnumerator | Present) != 0) return [];
            var buffer = new char[length];
            uint result = CM_Get_Device_ID_ListW(enumerator, buffer, length, ByEnumerator | Present);
            // A device plugged in between the two calls makes the list longer than the size asked for.
            if (result == BufferSmall) continue;
            return result != 0 ? [] : new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        }
        return [];
    }

    static byte[]? Property(uint node, in PropertyKey key, uint expected)
    {
        uint size = 0;
        const uint BufferSmall = 0x1a;
        if (CM_Get_DevNode_PropertyW(node, key, out uint type, null, ref size, 0) != BufferSmall || type != expected || size is 0 or > 1 << 20) return null;
        var bytes = new byte[size];
        return CM_Get_DevNode_PropertyW(node, key, out type, bytes, ref size, 0) == 0 && type == expected ? bytes[..(int)size] : null;
    }
    static string? Read(uint node, in PropertyKey key) => Property(node, key, 0x12) is { } bytes ? Encoding.Unicode.GetString(bytes).TrimEnd('\0') : null;
    static string[] Strings(uint node, in PropertyKey key) => Property(node, key, 0x2012) is { } bytes ? Encoding.Unicode.GetString(bytes).Split('\0', StringSplitOptions.RemoveEmptyEntries) : [];
    static uint Number(uint node, in PropertyKey key) => Property(node, key, 0x07) is { Length: 4 } bytes ? BitConverter.ToUInt32(bytes) : 0;
}
