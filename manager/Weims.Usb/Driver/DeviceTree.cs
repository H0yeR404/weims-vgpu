// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;
using System.Text;

namespace Weims.Usb.Driver;

/// <summary>
/// Windows' configuration manager (cfgmgr32), for one device and its children: present or not, started or not,
/// its filter drivers, its children. Reading needs no rights; changing the filters needs an administrator.
/// </summary>
public static class DeviceTree
{
    const uint Phantom = 1, UpperFiltersProperty = 0x12, LowerFiltersProperty = 0x13, DescriptionProperty = 0x01, ServiceProperty = 0x05, ClassProperty = 0x08, ConfigFlagsProperty = 0x0B;
    const uint NoSuchValue = 0x25, BufferSmall = 0x1a, ProblemDisabled = 22;

    static uint Locate(string id, bool phantom) => CM_Locate_DevNodeW(out uint node, id, phantom ? Phantom : 0) == 0 ? node : 0;

    public static bool Present(string id) => Locate(id, false) != 0;

    /// <summary>Started, not started, with a problem code, or not present: for a log line.</summary>
    public static string Status(string id)
    {
        uint node = Locate(id, false);
        if (node == 0) return "not present";
        if (CM_Get_DevNode_Status(out uint status, out uint problem, node, 0) != 0) return "unknown";
        return ((status & 0x8) != 0 ? "started" : "not started") + (problem != 0 ? $", problem {problem}" : "");
    }

    public static bool Started(string id) { uint node = Locate(id, false); return node != 0 && CM_Get_DevNode_Status(out uint status, out _, node, 0) == 0 && (status & 0x8) != 0; }
    public static bool Disabled(string id) { uint node = Locate(id, false); return node != 0 && CM_Get_DevNode_Status(out _, out uint problem, node, 0) == 0 && problem == ProblemDisabled; }

    static byte[]? Raw(uint node, uint property)
    {
        uint length = 0;
        uint rc = CM_Get_DevNode_Registry_PropertyW(node, property, out _, null, ref length, 0);
        if (rc == NoSuchValue) return null;
        if (rc != BufferSmall) throw new IOException($"reading device property {property}: {rc}");
        var data = new byte[length];
        rc = CM_Get_DevNode_Registry_PropertyW(node, property, out _, data, ref length, 0);
        if (rc != 0) throw new IOException($"reading device property {property}: {rc}");
        return data[..(int)length];
    }

    static string? Text(string id, uint property) { uint n = Locate(id, true); return n == 0 || Raw(n, property) is not { } d ? null : Encoding.Unicode.GetString(d).TrimEnd('\0'); }
    public static string? Description(string id) => Text(id, DescriptionProperty);
    public static string? Service(string id) => Text(id, ServiceProperty);
    public static string? Class(string id) => Text(id, ClassProperty);

    /// <summary>The device's UpperFilters or LowerFilters; empty where it has none. The device may be absent: its registry entry holds them.</summary>
    public static string[] Filters(string id, bool upper)
    {
        uint n = Locate(id, true);
        if (n == 0) throw new IOException("no such device");
        return Raw(n, upper ? UpperFiltersProperty : LowerFiltersProperty) is { } d ? Encoding.Unicode.GetString(d).Split('\0', StringSplitOptions.RemoveEmptyEntries) : [];
    }

    /// <summary>Sets UpperFilters or LowerFilters (an administrator's right); none removes the value. Takes effect at the device's next start.</summary>
    public static void SetFilters(string id, bool upper, IReadOnlyList<string> filters)
    {
        uint n = Locate(id, true);
        if (n == 0) throw new IOException("no such device");
        uint property = upper ? UpperFiltersProperty : LowerFiltersProperty;
        uint rc;
        if (filters.Count == 0) { rc = CM_Set_DevNode_Registry_PropertyW(n, property, null, 0, 0); if (rc == NoSuchValue) rc = 0; }
        else { var data = Encoding.Unicode.GetBytes(string.Join('\0', filters) + "\0\0"); rc = CM_Set_DevNode_Registry_PropertyW(n, property, data, (uint)data.Length, 0); }
        if (rc != 0) throw new IOException($"setting {(upper ? "UpperFilters" : "LowerFilters")}: {rc}");
    }

    /// <summary>The instance IDs of the device's children: for a USB device, its functions or interfaces.</summary>
    public static IReadOnlyList<string> Children(string id)
    {
        var list = new List<string>();
        uint node = Locate(id, false);
        if (node == 0 || CM_Get_Child(out uint child, node, 0) != 0) return list;
        do
        {
            var buffer = new char[400];
            if (CM_Get_Device_IDW(child, buffer, (uint)buffer.Length, 0) == 0) list.Add(new string(buffer).TrimEnd('\0'));
        } while (CM_Get_Sibling(out child, child, 0) == 0);
        return list;
    }

    /// <summary>When Windows last saw the device arrive (DEVPKEY_Device_LastArrivalDate, a FILETIME), or 0.</summary>
    public static long Arrival(string id)
    {
        uint node = Locate(id, false);
        if (node == 0) return 0;
        var key = new DevPropKey { Format = new Guid("83da6326-97a6-4088-9453-a1923f573b29"), Id = 102 };
        var value = new byte[8];
        uint size = 8;
        return CM_Get_DevNode_PropertyW(node, ref key, out uint type, value, ref size, 0) == 0 && type == 0x10 && size == 8 ? BitConverter.ToInt64(value) : 0;
    }

    /// <summary>Whether ConfigFlags marks the device disabled; such a device starts disabled the next time it appears. Read from its registry entry.</summary>
    public static bool MarkedDisabled(string id)
    {
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + id);
        return key?.GetValue("ConfigFlags") is int flags && (flags & 1) != 0;
    }

    /// <summary>
    /// Takes the disabled mark off a device that is not present (an administrator's right), so that it starts
    /// enabled when it appears again, and answers whether it is off now. A present device is enabled by pnputil
    /// instead. (The test script of 2026-12-09 read property 0x0A, the driver key, as the flags, so it never wrote
    /// them, and an absent function looked impossible to enable; CM_DRP_CONFIGFLAGS is 0x0B.)
    /// </summary>
    public static bool ClearDisabledMark(string id)
    {
        if (!MarkedDisabled(id)) return true;
        uint n = Locate(id, true);
        if (n == 0 || Raw(n, ConfigFlagsProperty) is not { Length: 4 } d) return false;
        var data = BitConverter.GetBytes(BitConverter.ToUInt32(d) & ~1u);
        return CM_Set_DevNode_Registry_PropertyW(n, ConfigFlagsProperty, data, 4, 0) == 0 && !MarkedDisabled(id);
    }

    [StructLayout(LayoutKind.Sequential)] struct DevPropKey { public Guid Format; public uint Id; }
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern uint CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)] static extern uint CM_Set_DevNode_Registry_PropertyW(uint node, uint property, byte[]? data, uint length, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)] static extern uint CM_Get_DevNode_Registry_PropertyW(uint node, uint property, out uint type, byte[]? data, ref uint length, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)] static extern uint CM_Get_DevNode_Status(out uint status, out uint problem, uint node, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)] static extern uint CM_Get_Child(out uint child, uint node, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)] static extern uint CM_Get_Sibling(out uint sibling, uint node, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern uint CM_Get_Device_IDW(uint node, char[] buffer, uint length, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)] static extern uint CM_Get_DevNode_PropertyW(uint node, ref DevPropKey key, out uint type, byte[] buffer, ref uint size, uint flags);
}
