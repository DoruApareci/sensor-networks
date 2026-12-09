using System.Buffers.Binary;
using SensorApp.Core.Protocol;
using Xunit;

namespace SensorApp.Tests;

public class ProtocolTests
{
    [Fact]
    public void AcceptsNanoHc05FirmwareVersionTwo()
    {
        Assert.Equal((byte)2, GpsProtocol.Version);
        var info = GpsProtocol.ParseInfo([2, 0, 2, 0, 5, 0, 0, 0]);
        Assert.Equal(5, info.BoardId);
        Assert.Equal("0.2.0", info.Firmware);
    }

    [Fact]
    public void DecodesSignedCoordinatesUnitsAndUtcFromFirmwareLayout()
    {
        byte[] data = new byte[20];
        BinaryPrimitives.WriteInt32LittleEndian(data, -338651430);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), 1512099000);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8), -1234);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(12), 1000);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(14), 12345);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(16), 1735689600);
        var position = GpsProtocol.ParsePosition(data);
        Assert.Equal(-33.865143, position.Latitude, 7);
        Assert.Equal(151.2099, position.Longitude, 7);
        Assert.Equal(-12.34, position.AltitudeMetres, 2);
        Assert.Equal(36, position.SpeedKmh);
        Assert.Equal(123.45, position.CourseDegrees, 2);
        Assert.Equal(new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), position.UtcTime);
    }

    [Fact]
    public void DecodesUnknownSentinelsAndPreservesFutureStateValues()
    {
        byte[] state = [99, 99, 0, 7, 255, 255, 255, 0, 12, 0, 255, 255, 0x78, 0x56, 0x34, 0x12, 0];
        var parsed = GpsProtocol.ParseState(state);
        Assert.Equal((GpsState)99, parsed.State);
        Assert.Equal((GpsError)99, parsed.Error);
        Assert.Null(parsed.Hdop);
        Assert.Null(parsed.BatteryPercent);
        Assert.Null(parsed.FixAgeSeconds);
        Assert.Equal(12, parsed.SearchSeconds);
        Assert.Equal(0x12345678u, parsed.UptimeSeconds);
        Assert.Null(GpsProtocol.ParsePosition(new byte[20]).UtcTime);
    }

    [Fact]
    public void DecodesAllStateFieldsAndBatteryKnownFlag()
    {
        byte[] state = [4, 0, 0x7f, 9, 125, 0, 14, 0, 0, 0, 2, 0, 60, 0, 0, 0];
        var parsed = GpsProtocol.ParseState(state);
        Assert.Equal(GpsState.FixAcquired, parsed.State);
        Assert.Equal(9, parsed.Satellites);
        Assert.Equal(1.25, parsed.Hdop);
        Assert.Equal(14, parsed.BatteryPercent);
        Assert.True(parsed.Flags.HasFlag(StateFlags.LowBattery));
        state[2] = 0;
        Assert.Null(GpsProtocol.ParseState(state).BatteryPercent);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    [InlineData(21)]
    public void RejectsTruncatedAndOversizedStatePackets(int length) =>
        Assert.Throws<InvalidDataException>(() => GpsProtocol.ParseState(new byte[length]));

    [Fact]
    public void RejectsBadCoordinatesSettingsAndProtocolVersion()
    {
        byte[] position = new byte[20];
        BinaryPrimitives.WriteInt32LittleEndian(position, 910000000);
        Assert.Throws<InvalidDataException>(() => GpsProtocol.ParsePosition(position));
        BinaryPrimitives.WriteInt32LittleEndian(position, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(position.AsSpan(14), 36000);
        Assert.Throws<InvalidDataException>(() => GpsProtocol.ParsePosition(position));
        Assert.Throws<InvalidDataException>(() => GpsProtocol.ParsePosition(new byte[19]));
        Assert.Throws<InvalidDataException>(() => GpsProtocol.ParseResponse([1, 2]));
        Assert.Throws<InvalidDataException>(() => GpsProtocol.ParseSettings([0, 0, 0, 0, 1]));
        Assert.Throws<ProtocolVersionException>(() => GpsProtocol.ParseInfo([1, 0, 1, 0, 1, 0, 0, 0]));
    }

    [Fact]
    public void EncodesFirmwareExampleAndChecksPayloadBounds()
    {
        Assert.Equal(new byte[] { 0x20, 8, 0xf4, 1 }, GpsProtocol.Encode(GpsCommand.SetUpdateInterval, 8, GpsProtocol.UInt16Payload(500)));
        Assert.Equal(19, GpsProtocol.Encode(GpsCommand.Ping, 1, new byte[17]).Length);
        Assert.Throws<ArgumentOutOfRangeException>(() => GpsProtocol.Encode(GpsCommand.Ping, 1, new byte[18]));
        Assert.Throws<ArgumentException>(() => GpsProtocol.Encode(GpsCommand.Stop, 1, [1]));
        Assert.Throws<ArgumentOutOfRangeException>(() => GpsProtocol.Encode(GpsCommand.SetUpdateInterval, 1, [199, 0]));
    }
}
