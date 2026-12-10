// SPDX-License-Identifier: GPL-2.0-or-later
using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Weims.Usb.Disk;

/// <summary>Windows' disk and volume control codes, and the few calls around them, shared by the disk classes.</summary>
static class DiskIo
{
    public const uint StorageGetDeviceNumber = 0x2D1080, StorageQueryProperty = 0x2D1400, StorageCheckVerify2 = 0x2D0800;
    public const uint DiskGetDriveGeometryEx = 0x700A0, DiskGetLengthInfo = 0x7405C, DiskGetDriveLayoutEx = 0x70050, DiskUpdateProperties = 0x70140;
    public const uint DiskGetAttributes = 0x700F0, DiskSetAttributes = 0x7C0F4;
    public const uint VolumeGetDiskExtents = 0x560000;
    public const uint LockVolume = 0x90018, UnlockVolume = 0x9001C, DismountVolume = 0x90020;
    public const int BusTypeUsb = 7;
    public const ulong AttributeOffline = 1;

    const uint GenericRead = 0x80000000, GenericWrite = 0x40000000, ShareRead = 1, ShareWrite = 2, OpenExisting = 3;

    /// <summary>Win32 errors that mean the disk is no longer there, or its medium is out.</summary>
    public static bool Gone(int error) => error is 21 /* not ready */ or 55 /* device does not exist */ or 433 /* no such device */ or 1167 /* not connected */ or 2 /* not found */ or 3 or 1110 /* media changed */ or 1112 /* no media */;

    /// <summary>Opens a disk, volume or interface path. Access 0 reads properties without an administrator; read or write needs one.</summary>
    public static SafeFileHandle Open(string path, bool read, bool write, uint flags = 0)
    {
        var handle = CreateFileW(path, (read ? GenericRead : 0) | (write ? GenericWrite : 0), ShareRead | ShareWrite, 0, OpenExisting, flags, 0);
        if (handle.IsInvalid) { int e = Marshal.GetLastPInvokeError(); handle.Dispose(); throw Error(e, "opening " + path); }
        return handle;
    }

    public static Exception Error(int error, string what)
    {
        var message = $"{what}: {new Win32Exception(error).Message} ({error})";
        return Gone(error) ? new DiskGoneException(message) : new IOException(message, error);
    }

    /// <summary>A control request; the answer's bytes, or an exception with Windows' error.</summary>
    public static byte[] Control(SafeFileHandle handle, uint code, byte[]? input, int outputSize, string what)
    {
        var output = new byte[outputSize];
        if (!DeviceIoControl(handle, code, input, input?.Length ?? 0, output, outputSize, out int returned, 0))
            throw Error(Marshal.GetLastPInvokeError(), what);
        return output[..returned];
    }

    public static bool TryControl(SafeFileHandle handle, uint code, byte[]? input, int outputSize, out byte[] output, out int error)
    {
        output = new byte[outputSize];
        bool ok = DeviceIoControl(handle, code, input, input?.Length ?? 0, output, outputSize, out int returned, 0);
        error = ok ? 0 : Marshal.GetLastPInvokeError();
        output = output[..(ok ? returned : 0)];
        return ok;
    }

    /// <summary>The disk's size and logical sector size, from its geometry; works on a handle without access rights.</summary>
    public static (long Size, int SectorSize) Geometry(SafeFileHandle disk)
    {
        var g = Control(disk, DiskGetDriveGeometryEx, null, 256, "reading the disk's geometry");
        return (BinaryPrimitives.ReadInt64LittleEndian(g.AsSpan(24)), BinaryPrimitives.ReadInt32LittleEndian(g.AsSpan(20)));
    }

    public static int DeviceNumber(SafeFileHandle disk) => BinaryPrimitives.ReadInt32LittleEndian(Control(disk, StorageGetDeviceNumber, null, 12, "reading the disk's number").AsSpan(4));

    /// <summary>The disk's attributes word (bit 0 offline, bit 1 read-only).</summary>
    public static ulong Attributes(SafeFileHandle disk) => BinaryPrimitives.ReadUInt64LittleEndian(Control(disk, DiskGetAttributes, null, 16, "reading the disk's attributes").AsSpan(8));

    /// <summary>Sets or clears the offline attribute until Windows restarts or the disk is plugged in again (not persistent).</summary>
    public static void SetOffline(SafeFileHandle disk, bool offline)
    {
        var input = new byte[40];
        BinaryPrimitives.WriteUInt32LittleEndian(input, 40);
        input[4] = 0; // Persist: no
        BinaryPrimitives.WriteUInt64LittleEndian(input.AsSpan(8), offline ? AttributeOffline : 0);
        BinaryPrimitives.WriteUInt64LittleEndian(input.AsSpan(16), AttributeOffline);
        Control(disk, DiskSetAttributes, input, 0, offline ? "taking the disk offline" : "bringing the disk online");
    }

    /// <summary>The numbers of the disks a volume lies on.</summary>
    public static int[] VolumeDisks(SafeFileHandle volume)
    {
        if (!TryControl(volume, VolumeGetDiskExtents, null, 8 + 24 * 32, out var b, out _)) return [];
        int count = BinaryPrimitives.ReadInt32LittleEndian(b);
        return [.. Enumerable.Range(0, Math.Min(count, (b.Length - 8) / 24)).Select(i => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(8 + 24 * i))).Distinct()];
    }

    /// <summary>A volume's extents: disk number, byte offset, length.</summary>
    public static (int Disk, long Start, long Length)[] VolumeExtents(SafeFileHandle volume)
    {
        if (!TryControl(volume, VolumeGetDiskExtents, null, 8 + 24 * 32, out var b, out _)) return [];
        int count = BinaryPrimitives.ReadInt32LittleEndian(b);
        return [.. Enumerable.Range(0, Math.Min(count, (b.Length - 8) / 24)).Select(i => (BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(8 + 24 * i)), BinaryPrimitives.ReadInt64LittleEndian(b.AsSpan(16 + 24 * i)), BinaryPrimitives.ReadInt64LittleEndian(b.AsSpan(24 + 24 * i))))];
    }

    /// <summary>Every volume's name (\\?\Volume{…}\), with or without a drive letter.</summary>
    public static List<string> Volumes()
    {
        var list = new List<string>();
        var name = new char[64];
        nint find = FindFirstVolumeW(name, name.Length);
        if (find == -1) return list;
        try
        {
            do { list.Add(new string(name).TrimEnd('\0')); Array.Clear(name); } while (FindNextVolumeW(find, name, name.Length));
        }
        finally { FindVolumeClose(find); }
        return list;
    }

    /// <summary>The drive letters and folders a volume is mounted at.</summary>
    public static string[] VolumePaths(string volume)
    {
        var buffer = new char[1024];
        return GetVolumePathNamesForVolumeNameW(volume, buffer, buffer.Length, out _) ? new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries) : [];
    }

    /// <summary>The volume (\\?\Volume{…}\) a path lies on, or null.</summary>
    public static string? VolumeOf(string path)
    {
        var root = new char[1024];
        if (!GetVolumePathNameW(path, root, root.Length)) return null;
        var name = new char[64];
        return GetVolumeNameForVolumeMountPointW(new string(root).TrimEnd('\0'), name, name.Length) ? new string(name).TrimEnd('\0') : null;
    }

    /// <summary>The kernel's name of a volume, such as \Device\HarddiskVolume3.</summary>
    public static string? KernelName(string volume)
    {
        // "\\?\Volume{…}\" → "Volume{…}"
        var target = new char[512];
        return QueryDosDeviceW(volume[4..].TrimEnd('\\'), target, target.Length) > 0 ? new string(target).Split('\0')[0] : null;
    }

    /// <summary>Paths of every present interface of a class (disks: GUID_DEVINTERFACE_DISK).</summary>
    public static List<string> Interfaces(Guid interfaceClass)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            if (CM_Get_Device_Interface_List_SizeW(out uint length, ref interfaceClass, null, 0) != 0) return [];
            var buffer = new char[length];
            uint rc = CM_Get_Device_Interface_ListW(ref interfaceClass, null, buffer, length, 0);
            if (rc == 0x1a) continue; // a disk arrived between the two calls
            return rc != 0 ? [] : [.. new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries)];
        }
        return [];
    }

    /// <summary>The device instance an interface belongs to.</summary>
    public static string? InterfaceInstance(string path)
    {
        var key = new DevPropKey { Format = new Guid("78c34fc8-104a-4aca-9ea4-524d52996e57"), Id = 256 };
        uint size = 0;
        if (CM_Get_Device_Interface_PropertyW(path, ref key, out _, null, ref size, 0) != 0x1a) return null;
        var bytes = new byte[size];
        return CM_Get_Device_Interface_PropertyW(path, ref key, out uint type, bytes, ref size, 0) == 0 && type == 0x12 ? Encoding.Unicode.GetString(bytes, 0, (int)size).TrimEnd('\0') : null;
    }

    /// <summary>The nearest USB device (not an interface of one) above a device in the tree, or null.</summary>
    public static string? UsbAncestor(string instance)
    {
        if (CM_Locate_DevNodeW(out uint node, instance, 0) != 0) return null;
        for (int depth = 0; depth < 12 && CM_Get_Parent(out node, node, 0) == 0; depth++)
        {
            var buffer = new char[400];
            if (CM_Get_Device_IDW(node, buffer, (uint)buffer.Length, 0) != 0) return null;
            var id = new string(buffer).TrimEnd('\0');
            if (id.StartsWith(@"USB\VID_", StringComparison.OrdinalIgnoreCase) && !id.Contains("&MI_", StringComparison.OrdinalIgnoreCase)) return id;
        }
        return null;
    }

    [StructLayout(LayoutKind.Sequential)] struct DevPropKey { public Guid Format; public uint Id; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)] static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)] static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? input, int inputSize, byte[]? output, int outputSize, out int returned, nint overlapped);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)] static extern nint FindFirstVolumeW([Out] char[] name, int length);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)] static extern bool FindNextVolumeW(nint find, [Out] char[] name, int length);
    [DllImport("kernel32.dll", ExactSpelling = true)] static extern bool FindVolumeClose(nint find);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)] static extern bool GetVolumePathNamesForVolumeNameW(string volume, [Out] char[] names, int length, out int needed);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)] static extern bool GetVolumePathNameW(string path, [Out] char[] root, int length);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)] static extern bool GetVolumeNameForVolumeMountPointW(string mountPoint, [Out] char[] name, int length);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)] static extern int QueryDosDeviceW(string device, [Out] char[] target, int length);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern uint CM_Get_Device_Interface_List_SizeW(out uint length, ref Guid interfaceClass, string? device, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern uint CM_Get_Device_Interface_ListW(ref Guid interfaceClass, string? device, [Out] char[] buffer, uint length, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern uint CM_Get_Device_Interface_PropertyW(string path, ref DevPropKey key, out uint type, [Out] byte[]? buffer, ref uint size, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern uint CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)] static extern uint CM_Get_Parent(out uint parent, uint node, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern uint CM_Get_Device_IDW(uint node, [Out] char[] buffer, uint length, uint flags);
}
