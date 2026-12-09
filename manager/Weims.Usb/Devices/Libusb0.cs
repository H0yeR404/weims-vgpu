// SPDX-License-Identifier: GPL-2.0-or-later
using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Weims.Usb.Devices;

/// <summary>
/// One device through libusb-win32's driver, libusb0.sys, which names each device it is attached to
/// \\.\libusb0-NNNN. The requests are those of its driver_api.h (release 1.4.0.2): a libusb_request of 24 packed
/// bytes (a timeout, then a union) as the input of a DeviceIoControl, and the data as its output buffer. In filter
/// mode the driver sends every request straight to the device's PDO, so it knows no pipe until it has selected a
/// configuration itself (SetConfiguration).
/// </summary>
public sealed class Libusb0 : IDisposable
{
    const int RequestLength = 24;
    readonly SafeFileHandle handle;
    public string Path { get; }

    Libusb0(SafeFileHandle handle, string path) { this.handle = handle; Path = path; }

    /// <summary>The libusb0 devices present, as they can be opened, with their device descriptors.</summary>
    public static IEnumerable<(string Path, byte[] Descriptor)> List()
    {
        for (int i = 1; i < 256; i++)
        {
            string path = $@"\\.\libusb0-{i:D4}";
            Libusb0? device;
            try { device = Open(path); } catch (Win32Exception) { continue; }
            using (device)
            {
                byte[]? descriptor = null;
                try { descriptor = device.GetDescriptor(1, 0, 18); } catch (Win32Exception) { }
                if (descriptor is { Length: 18 }) yield return (path, descriptor);
            }
        }
    }

    public static Libusb0 Open(string path)
    {
        const uint GenericRead = 0x80000000, GenericWrite = 0x40000000, OpenExisting = 3;
        var h = CreateFileW(path, GenericRead | GenericWrite, 0, 0, OpenExisting, 0, 0);
        if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), path);
        return new Libusb0(h, path);
    }

    /// <summary>
    /// The Windows instance ID of the device behind this handle. libusb0 names the device's registry key
    /// (\REGISTRY\MACHINE\SYSTEM\ControlSet001\Enum\USB\VID_…\…\Device Parameters); the instance ID is the part
    /// between Enum and Device Parameters. Two devices of the same model are told apart by it.
    /// </summary>
    public string? InstanceId()
    {
        var name = new byte[512];
        int n;
        try { n = Call(Code(0x8FF, Buffered), Request(1000, 0), name, name.Length); } catch (Win32Exception) { return null; }
        var text = System.Text.Encoding.ASCII.GetString(name, 0, Math.Max(0, n)).TrimEnd('\0');
        int at = text.IndexOf(@"\Enum\", StringComparison.OrdinalIgnoreCase), end = text.LastIndexOf(@"\Device Parameters", StringComparison.OrdinalIgnoreCase);
        return at < 0 || end <= at ? null : text[(at + 6)..end];
    }

    /// <summary>The path of the libusb0 device for this Windows instance ID, or null while libusb0 has none.</summary>
    public static string? PathOf(string instanceId)
    {
        for (int i = 1; i < 256; i++)
        {
            string path = $@"\\.\libusb0-{i:D4}";
            Libusb0? device;
            try { device = Open(path); } catch (Win32Exception) { continue; }
            using (device) if (string.Equals(device.InstanceId(), instanceId, StringComparison.OrdinalIgnoreCase)) return path;
        }
        return null;
    }

    /// <summary>The first device with these IDs, or null.</summary>
    public static Libusb0? Find(ushort vendor, ushort product)
    {
        foreach (var (path, d) in List())
            if (BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(8)) == vendor && BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(10)) == product)
                return Open(path);
        return null;
    }

    static uint Code(int function, int method) => (0x22u << 16) | ((uint)function << 2) | (uint)method;
    const int Buffered = 0, InDirect = 1, OutDirect = 2;

    static byte[] Request(int timeout, params uint[] fields)
    {
        var r = new byte[RequestLength];
        BinaryPrimitives.WriteUInt32LittleEndian(r, (uint)timeout);
        for (int i = 0; i < fields.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(4 + 4 * i), fields[i]);
        return r;
    }

    int Call(uint code, byte[] request, byte[]? data, int length)
    {
        if (!DeviceIoControl(handle, code, request, request.Length, data, length, out int done, 0))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return done;
    }

    /// <summary>A standard GET_DESCRIPTOR to the device.</summary>
    public byte[] GetDescriptor(byte type, byte index, int length, int timeout = 5000)
    {
        var data = new byte[length];
        int n = Call(Code(0x809, Buffered), Request(timeout, type, index, 0, 0), data, length);
        return data[..n];
    }

    /// <summary>GET_CONFIGURATION, asked of the device itself.</summary>
    public byte GetConfiguration(int timeout = 5000)
    {
        var data = new byte[1];
        return Call(Code(0x802, Buffered), Request(timeout), data, 1) == 1 ? data[0] : (byte)0;
    }

    public void SetConfiguration(int value, int timeout = 5000) => Call(Code(0x801, Buffered), Request(timeout, (uint)value), null, 0);
    public void ClaimInterface(int number) => Call(Code(0x815, Buffered), Request(5000, (uint)number), null, 0);
    public void ReleaseInterface(int number) => Call(Code(0x816, Buffered), Request(5000, (uint)number), null, 0);
    public void ResetEndpoint(byte endpoint, int timeout = 5000) => Call(Code(0x80E, Buffered), Request(timeout, endpoint), null, 0);

    /// <summary>A bulk or interrupt OUT transfer; the bytes sent.</summary>
    public int Write(byte endpoint, byte[] data, int timeout = 5000) =>
        Call(Code(0x80A, InDirect), Request(timeout, endpoint, 0, 0, 0, 0), data, data.Length);

    /// <summary>A bulk or interrupt IN transfer into a buffer whose length is a multiple of the endpoint's packet size; the bytes received.</summary>
    public int Read(byte endpoint, byte[] data, int timeout = 5000) =>
        Call(Code(0x80B, OutDirect), Request(timeout, endpoint, 0, 0, 0, 0), data, data.Length);

    public void Dispose() => handle.Dispose();

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputLength, byte[]? output, int outputLength, out int returned, nint overlapped);
}
