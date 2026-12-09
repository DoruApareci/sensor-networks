using System.Buffers.Binary;

namespace SensorApp.Core.Protocol;

// Matches src/sensor-src/protocol.h v1. Multi-byte fields are little-endian.
public static class GpsProtocol
{
    public const byte Version = 1;
    public const int MaxPacket = 20;
    public static readonly Guid Service = Guid.Parse("f70e0001-c6eb-42d0-bc9c-45beae5bf039");
    public static readonly Guid Info = Guid.Parse("f70e0002-c6eb-42d0-bc9c-45beae5bf039");
    public static readonly Guid Command = Guid.Parse("f70e0003-c6eb-42d0-bc9c-45beae5bf039");
    public static readonly Guid Response = Guid.Parse("f70e0004-c6eb-42d0-bc9c-45beae5bf039");
    public static readonly Guid State = Guid.Parse("f70e0005-c6eb-42d0-bc9c-45beae5bf039");
    public static readonly Guid Position = Guid.Parse("f70e0006-c6eb-42d0-bc9c-45beae5bf039");

    public static DeviceInfo ParseInfo(ReadOnlySpan<byte> data)
    {
        RequireLength(data, 8);
        if (data[0] != Version)
            throw new ProtocolVersionException($"Protocol GPS v{data[0]} incompatibil. Aplicația acceptă v{Version}.");
        return new(data[0], $"{data[1]}.{data[2]}.{data[3]}", data[4], U16(data, 5));
    }

    public static SensorState ParseState(ReadOnlySpan<byte> data)
    {
        RequireLength(data, 16);
        var hdop = U16(data, 4);
        var age = U16(data, 10);
        return new((GpsState)data[0], (GpsError)data[1], (StateFlags)data[2], data[3],
            hdop == ushort.MaxValue ? null : hdop / 100d,
            data[6] <= 100 && ((StateFlags)data[2]).HasFlag(StateFlags.BatteryKnown) ? data[6] : null,
            U16(data, 8), age == ushort.MaxValue ? null : age, BinaryPrimitives.ReadUInt32LittleEndian(data[12..]));
    }

    public static GpsPosition ParsePosition(ReadOnlySpan<byte> data)
    {
        RequireLength(data, 20);
        double lat = BinaryPrimitives.ReadInt32LittleEndian(data) / 1e7;
        double lon = BinaryPrimitives.ReadInt32LittleEndian(data[4..]) / 1e7;
        if (lat is < -90 or > 90 || lon is < -180 or > 180)
            throw new InvalidDataException("Coordonate GPS în afara limitelor.");
        if (U16(data, 14) >= 36000)
            throw new InvalidDataException("Direcție GPS în afara limitelor.");
        uint time = BinaryPrimitives.ReadUInt32LittleEndian(data[16..]);
        return new(lat, lon, BinaryPrimitives.ReadInt32LittleEndian(data[8..]) / 100d,
            U16(data, 12) * 0.036, U16(data, 14) / 100d,
            time == 0 ? null : DateTimeOffset.FromUnixTimeSeconds(time));
    }

    public static SensorSettings ParseSettings(ReadOnlySpan<byte> data)
    {
        RequireLength(data, 5);
        ushort interval = U16(data, 0);
        if (interval is < 200 or > 60000 || data[4] > 1)
            throw new InvalidDataException("Setări GPS invalide.");
        return new(interval, U16(data, 2), data[4] == 1);
    }

    public static CommandResponse ParseResponse(ReadOnlySpan<byte> data)
    {
        RequireLength(data, 3);
        return new((GpsCommand)data[0], data[1], (ResponseStatus)data[2], data[3..].ToArray());
    }

    public static byte[] Encode(GpsCommand command, byte sequence, ReadOnlySpan<byte> payload)
    {
        if (payload.Length > 17)
            throw new ArgumentOutOfRangeException(nameof(payload), "Răspunsul trebuie să încapă în 20 octeți.");
        bool setting = command is GpsCommand.SetUpdateInterval or GpsCommand.SetSearchTimeout;
        if ((setting && payload.Length != 2) || (!setting && command != GpsCommand.Ping && !payload.IsEmpty))
            throw new ArgumentException("Lungime de comandă invalidă.", nameof(payload));
        if (command == GpsCommand.SetUpdateInterval && U16(payload, 0) is < 200 or > 60000)
            throw new ArgumentOutOfRangeException(nameof(payload));
        byte[] packet = new byte[2 + payload.Length];
        packet[0] = (byte)command;
        packet[1] = sequence;
        payload.CopyTo(packet.AsSpan(2));
        return packet;
    }

    public static byte[] UInt16Payload(ushort value)
    {
        byte[] data = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(data, value);
        return data;
    }

    private static ushort U16(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);

    private static void RequireLength(ReadOnlySpan<byte> data, int minimum)
    {
        if (data.Length < minimum || data.Length > MaxPacket)
            throw new InvalidDataException($"Pachet GPS invalid: {data.Length} octeți, minim {minimum}, maxim {MaxPacket}.");
    }
}

public enum GpsState : byte { Booting, Idle, Starting, Searching, FixAcquired, FixLost, SearchTimeout, Error }
public enum GpsError : byte { None, NotResponding, BadData, FixTimeout, BleInitFailed }
[Flags]
public enum StateFlags : byte
{
    GpsPowered = 1, GpsData = 2, LocationValid = 4, AltitudeValid = 8,
    TimeValid = 16, LowBattery = 32, BatteryKnown = 64
}
public enum GpsCommand : byte
{
    Ping = 0x01, GetInfo = 0x02, GetState = 0x03, GetPosition = 0x04,
    Start = 0x10, Stop = 0x11, Restart = 0x12,
    SetUpdateInterval = 0x20, SetSearchTimeout = 0x21, GetSettings = 0x22
}
public enum ResponseStatus : byte { Ok, UnknownCommand, InvalidLength, InvalidValue, InvalidState, NoFix }
public sealed record DeviceInfo(byte ProtocolVersion, string Firmware, byte BoardId, ushort Capabilities);
public sealed record SensorState(GpsState State, GpsError Error, StateFlags Flags, byte Satellites,
    double? Hdop, int? BatteryPercent, ushort SearchSeconds, ushort? FixAgeSeconds, uint UptimeSeconds);
public sealed record GpsPosition(double Latitude, double Longitude, double AltitudeMetres,
    double SpeedKmh, double CourseDegrees, DateTimeOffset? UtcTime);
public sealed record SensorSettings(ushort UpdateIntervalMs, ushort SearchTimeoutSeconds, bool AutoStart);
public sealed record CommandResponse(GpsCommand Command, byte Sequence, ResponseStatus Status, byte[] Payload);
public sealed class ProtocolVersionException(string message) : IOException(message);
public sealed class SensorCommandException(GpsCommand command, ResponseStatus status)
    : IOException(status switch
    {
        ResponseStatus.InvalidState => "Comanda nu este permisă în starea curentă a GPS-ului.",
        ResponseStatus.NoFix => "Receptorul nu are încă o poziție GPS validă.",
        ResponseStatus.UnknownCommand => "Firmware-ul nu recunoaște comanda solicitată.",
        ResponseStatus.InvalidLength or ResponseStatus.InvalidValue => "Senzorul a refuzat parametrii comenzii.",
        _ => $"Senzorul a raportat eroarea {(byte)status}."
    })
{
    public GpsCommand Command { get; } = command;
    public ResponseStatus Status { get; } = status;
}
