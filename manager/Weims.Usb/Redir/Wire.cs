// SPDX-License-Identifier: GPL-2.0-or-later
using System.Buffers.Binary;

namespace Weims.Usb.Redir;

/// <summary>
/// The usbredir protocol, version 0.7, as QEMU's <c>usb-redir</c> device speaks it through libusbredirparser
/// (the usbredir project's usbredirproto.h and usb-redirection-protocol.md). Every integer is little-endian
/// and every structure is packed.
/// </summary>
public enum RedirType : uint
{
    Hello, DeviceConnect, DeviceDisconnect, Reset, InterfaceInfo, EpInfo, SetConfiguration, GetConfiguration,
    ConfigurationStatus, SetAltSetting, GetAltSetting, AltSettingStatus, StartIsoStream, StopIsoStream, IsoStreamStatus,
    StartInterruptReceiving, StopInterruptReceiving, InterruptReceivingStatus, AllocBulkStreams, FreeBulkStreams,
    BulkStreamsStatus, CancelDataPacket, FilterReject, FilterFilter, DeviceDisconnectAck, StartBulkReceiving,
    StopBulkReceiving, BulkReceivingStatus,
    ControlPacket = 100, BulkPacket, IsoPacket, InterruptPacket, BufferedBulkPacket
}

/// <summary>Capability bits of the hello packet's first word.</summary>
[Flags]
public enum RedirCaps : uint
{
    None = 0, BulkStreams = 1 << 0, ConnectDeviceVersion = 1 << 1, Filter = 1 << 2, DeviceDisconnectAck = 1 << 3,
    EpInfoMaxPacketSize = 1 << 4, Ids64 = 1 << 5, BulkLength32 = 1 << 6, BulkReceiving = 1 << 7
}

/// <summary>A transfer's outcome; the values are the protocol's.</summary>
public enum UsbStatus : byte { Success, Cancelled, Invalid, IoError, Stall, Timeout, Babble }

/// <summary>A device's speed; the values are the protocol's.</summary>
public enum UsbSpeed : byte { Low, Full, High, Super, Unknown = 255 }

/// <summary>One packet: the protocol header's type and id, the type's own header, and the data after it.</summary>
public sealed record RedirPacket(RedirType Type, ulong Id, byte[] Header, byte[] Data);

public static class Wire
{
    public const int VersionLength = 64, Endpoints = 32, MaxInterfaces = 32;
    /// <summary>libusbredirparser refuses a bulk transfer above this, and a packet above this and 1024 bytes.</summary>
    public const int MaxBulkTransfer = 128 << 20, MaxPacket = 1024 + MaxBulkTransfer;
    /// <summary>What usbredir uses where an endpoint does not exist.</summary>
    public const byte TypeControl = 0, TypeIso = 1, TypeBulk = 2, TypeInterrupt = 3, TypeInvalid = 255;

    /// <summary>The index of an endpoint address in the protocol's tables of 32: OUT 0-15, then IN 0-15.</summary>
    public static int Index(byte endpoint) => ((endpoint & 0x80) >> 3) | (endpoint & 0x0f);
    public static byte Address(int index) => (byte)(((index & 0x10) << 3) | (index & 0x0f));

    /// <summary>A capability changes a packet's layout only when both ends have it.</summary>
    public static int HeaderLength(RedirCaps ours, RedirCaps peer) => (ours & peer).HasFlag(RedirCaps.Ids64) ? 16 : 12;

    /// <summary>The length of a type's own header, or -1 for a type this version does not know.</summary>
    public static int TypeHeaderLength(RedirType type, RedirCaps ours, RedirCaps peer)
    {
        var both = ours & peer;
        return type switch
        {
            RedirType.Hello => VersionLength,
            RedirType.DeviceConnect => both.HasFlag(RedirCaps.ConnectDeviceVersion) ? 10 : 8,
            RedirType.DeviceDisconnect or RedirType.Reset or RedirType.GetConfiguration or RedirType.CancelDataPacket
                or RedirType.FilterReject or RedirType.FilterFilter or RedirType.DeviceDisconnectAck => 0,
            RedirType.InterfaceInfo => 4 + 4 * MaxInterfaces,
            RedirType.EpInfo => both.HasFlag(RedirCaps.BulkStreams) ? 288 : both.HasFlag(RedirCaps.EpInfoMaxPacketSize) ? 160 : 96,
            RedirType.SetConfiguration or RedirType.GetAltSetting or RedirType.StopIsoStream
                or RedirType.StartInterruptReceiving or RedirType.StopInterruptReceiving => 1,
            RedirType.ConfigurationStatus or RedirType.SetAltSetting or RedirType.IsoStreamStatus or RedirType.InterruptReceivingStatus => 2,
            RedirType.AltSettingStatus or RedirType.StartIsoStream => 3,
            RedirType.AllocBulkStreams => 8,
            RedirType.FreeBulkStreams => 4,
            RedirType.BulkStreamsStatus => 9,
            RedirType.StartBulkReceiving or RedirType.BufferedBulkPacket or RedirType.ControlPacket => 10,
            RedirType.StopBulkReceiving => 5,
            RedirType.BulkReceivingStatus => 6,
            RedirType.BulkPacket => both.HasFlag(RedirCaps.BulkLength32) ? 10 : 8,
            RedirType.IsoPacket or RedirType.InterruptPacket => 4,
            _ => -1
        };
    }

    /// <summary>One packet as the bytes that go on the wire.</summary>
    public static byte[] Frame(RedirType type, ulong id, ReadOnlySpan<byte> header, ReadOnlySpan<byte> data, int headerLength)
    {
        var bytes = new byte[headerLength + header.Length + data.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, (uint)type);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), (uint)(header.Length + data.Length));
        if (headerLength == 16) BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(8), id);
        else BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), (uint)id);
        header.CopyTo(bytes.AsSpan(headerLength));
        data.CopyTo(bytes.AsSpan(headerLength + header.Length));
        return bytes;
    }

    /// <summary>The hello packet's header and data: a version text of 64 bytes, then the capability words.</summary>
    public static (byte[] Header, byte[] Data) Hello(string version, RedirCaps caps)
    {
        var header = new byte[VersionLength];
        // The text must end in a zero inside its 64 bytes.
        System.Text.Encoding.ASCII.GetBytes(version.AsSpan(0, Math.Min(version.Length, VersionLength - 1)), header);
        var data = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(data, (uint)caps);
        return (header, data);
    }

    public static ushort U16(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadUInt16LittleEndian(bytes[at..]);
    public static uint U32(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadUInt32LittleEndian(bytes[at..]);
    public static void U16(Span<byte> bytes, int at, int value) => BinaryPrimitives.WriteUInt16LittleEndian(bytes[at..], (ushort)value);
    public static void U32(Span<byte> bytes, int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(bytes[at..], value);
}
