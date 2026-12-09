// SPDX-License-Identifier: GPL-2.0-or-later
using Weims.Usb.Redir;

namespace Weims.Usb.Devices;

/// <summary>The eight bytes that begin a control transfer.</summary>
public readonly record struct UsbSetup(byte RequestType, byte Request, ushort Value, ushort Index, ushort Length)
{
    public bool In => (RequestType & 0x80) != 0;
}

/// <summary>How a transfer ended and how many bytes it moved.</summary>
public readonly record struct UsbResult(UsbStatus Status, int Length = 0)
{
    public static implicit operator UsbResult(UsbStatus status) => new(status);
}

/// <summary>
/// A USB device the guest is given: a physical one behind a Windows driver, or a simulated one in the tests.
/// A method that starts a transfer must hand the request to the device before it returns its task: the caller
/// starts the transfers of one endpoint in the guest's order and relies on the device taking them in that order.
/// Cancelling the token aborts the transfer, which then ends as <see cref="UsbStatus.Cancelled"/> or by throwing
/// <see cref="OperationCanceledException"/>.
/// </summary>
public interface IUsbDevice : IAsyncDisposable
{
    UsbSpeed Speed { get; }
    /// <summary>The device descriptor, 18 bytes.</summary>
    ReadOnlyMemory<byte> DeviceDescriptor { get; }
    /// <summary>The descriptor of the configuration the device is in with all that follows it, or empty while it is in none.</summary>
    ReadOnlyMemory<byte> ActiveConfiguration { get; }
    Task<UsbStatus> SetConfiguration(byte value, CancellationToken token);
    Task<UsbStatus> SetInterface(byte number, byte alternate, CancellationToken token);
    /// <summary>A control transfer other than the two above; <paramref name="data"/> is what goes out, or the room for what comes in.</summary>
    Task<UsbResult> Control(UsbSetup setup, Memory<byte> data, CancellationToken token);
    /// <summary>A bulk or interrupt transfer. An empty <paramref name="data"/> on an OUT endpoint is a zero-length packet.</summary>
    Task<UsbResult> Transfer(byte endpoint, Memory<byte> data, CancellationToken token);
    /// <summary>Clears an endpoint's halt on the device and in the host's driver.</summary>
    Task<UsbStatus> ClearHalt(byte endpoint, CancellationToken token);
    /// <summary>What a guest's port reset does to this device. A device that must not be reset does nothing.</summary>
    Task<UsbStatus> Reset(CancellationToken token);
    /// <summary>Completes when the device has left the host.</summary>
    Task Gone { get; }
}

public sealed record UsbEndpoint(byte Address, byte Attributes, ushort MaxPacketSize, byte Interval)
{
    public byte Type => (byte)(Attributes & 3);
}

public sealed record UsbAltSetting(byte Interface, byte Alternate, byte Class, byte SubClass, byte Protocol, IReadOnlyList<UsbEndpoint> Endpoints);

/// <summary>A configuration descriptor taken apart. A descriptor from a device is not trusted: a length that leads nowhere ends the parse.</summary>
public sealed class UsbConfiguration
{
    public byte Value { get; }
    public IReadOnlyList<UsbAltSetting> Settings { get; }
    /// <summary>The interface numbers, in the order the descriptor names them.</summary>
    public IReadOnlyList<byte> Interfaces { get; }

    UsbConfiguration(byte value, List<UsbAltSetting> settings)
    {
        Value = value; Settings = settings;
        Interfaces = settings.Select(s => s.Interface).Distinct().ToList();
    }

    public UsbAltSetting? Find(byte number, byte alternate) => Settings.FirstOrDefault(s => s.Interface == number && s.Alternate == alternate);

    public static UsbConfiguration? Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 9 || bytes[0] < 9 || bytes[1] != 2) return null;
        var settings = new List<UsbAltSetting>();
        List<UsbEndpoint>? endpoints = null;
        for (int at = bytes[0]; at + 2 <= bytes.Length;)
        {
            int length = bytes[at];
            if (length < 2 || at + length > bytes.Length) break;
            if (bytes[at + 1] == 4 && length >= 9)
            {
                endpoints = [];
                settings.Add(new(bytes[at + 2], bytes[at + 3], bytes[at + 5], bytes[at + 6], bytes[at + 7], endpoints));
            }
            else if (bytes[at + 1] == 5 && length >= 7 && endpoints != null)
                endpoints.Add(new(bytes[at + 2], bytes[at + 3], Wire.U16(bytes, at + 4), bytes[at + 6]));
            at += length;
        }
        return new(bytes[5], settings);
    }
}
