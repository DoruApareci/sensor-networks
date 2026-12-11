using SensorApp.Core.Protocol;
using SensorApp.Core.Services;
using Xunit;

namespace SensorApp.Tests;

public class SatelliteTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-11T12:00:00Z");
    private static byte[] First(byte id = 1) => [id, 0, 2, 4, 5, 1, 45, 0, 0, 168, 2, 30, 90, 0, 35, 3, 0, 180, 0, 127];
    private static byte[] Last(byte id = 1) => [id, 1, 2, 4, 5, 4, 90, 14, 1, 178];

    [Fact]
    public void AssemblesOnlyCompleteSnapshotsWithRealAnglesAndUsedIds()
    {
        var assembler = new SatelliteSnapshotAssembler();
        Assert.Null(assembler.Accept(First(), Now));
        var sky = Assert.IsType<SatelliteSnapshot>(assembler.Accept(Last(), Now.AddMilliseconds(200)));
        Assert.True(sky.IsValid);
        Assert.True(sky.UsedIdsKnown);
        Assert.Equal(4, sky.VisibleCount);
        Assert.Equal(4, sky.Satellites.Count);
        Assert.True(sky.Satellites[0].UsedInFix);
        Assert.False(sky.Satellites[1].UsedInFix);
        Assert.Equal((byte)40, sky.Satellites[0].SignalDbHz);
        Assert.Null(sky.Satellites[2].SignalDbHz);
        Assert.Equal((ushort)270, sky.Satellites[3].AzimuthDegrees);
        Assert.Null(assembler.Accept(Last(), Now));
    }

    [Fact]
    public void UnknownFieldsAndExpiredSnapshotNeverInventPositions()
    {
        var assembler = new SatelliteSnapshotAssembler();
        var sky = Assert.IsType<SatelliteSnapshot>(assembler.Accept([1, 0, 1, 1, 4, 7, 255, 255, 255, 127], Now));
        var satellite = Assert.Single(sky.Satellites);
        Assert.Null(satellite.ElevationDegrees);
        Assert.Null(satellite.AzimuthDegrees);
        Assert.Null(satellite.SignalDbHz);
        Assert.Null(satellite.UsedInFix);
        Assert.Null(GeoGeometry.ProjectSatellite(satellite));
        var expired = Assert.IsType<SatelliteSnapshot>(assembler.Accept([2, 0, 1, 0, 0], Now));
        Assert.False(expired.IsValid);
        Assert.Empty(expired.Satellites);
    }

    [Fact]
    public void MissingChangedOrLateChunksDiscardThePartialSnapshot()
    {
        var assembler = new SatelliteSnapshotAssembler();
        Assert.Null(assembler.Accept(Last(), Now));
        Assert.Null(assembler.Accept(First(), Now));
        Assert.Null(assembler.Accept(Last(2), Now));
        Assert.Null(assembler.Accept(First(), Now));
        Assert.Null(assembler.Accept(Last(), Now.AddSeconds(3)));
        Assert.Null(assembler.Accept(First(), Now));
        assembler.Reset();
        Assert.Null(assembler.Accept(Last(), Now));
        Assert.Null(assembler.Accept(First(3), Now));
        Assert.NotNull(assembler.Accept(Last(3), Now));
    }

    [Theory]
    [InlineData("0100010104075B000028")] // elevation > 90
    [InlineData("01000101040701680128")] // azimuth > 359
    [InlineData("01000101040701000064")] // SNR > 99
    [InlineData("01000101040001000028")] // zero PRN
    [InlineData("01000100040701000028")] // more entries than visible
    [InlineData("01000101000701000028")] // invalid snapshot with entries
    [InlineData("01000204040701000028")] // short non-final chunk
    [InlineData("010001010407010000")] // partial entry
    public void RejectsMalformedData(string hex) => Assert.Throws<InvalidDataException>(() =>
        new SatelliteSnapshotAssembler().Accept(Convert.FromHexString(hex), Now));

    [Fact]
    public void RejectsDuplicateIdsAndChangedMetadata()
    {
        var assembler = new SatelliteSnapshotAssembler();
        assembler.Accept(First(), Now);
        byte[] duplicate = Last();
        duplicate[5] = 1;
        Assert.Throws<InvalidDataException>(() => assembler.Accept(duplicate, Now));
        assembler.Accept(First(2), Now);
        byte[] changed = Last(2);
        changed[3] = 5;
        Assert.Throws<InvalidDataException>(() => assembler.Accept(changed, Now));
    }

    [Fact]
    public void SatelliteFramesReachClientAndResetAcrossConnections()
    {
        var transport = new FakeSensorTransport();
        using var client = new SensorClient(transport);
        var received = new List<SatelliteSnapshot>();
        client.SatellitesReceived += (_, sky) => received.Add(sky);
        var decoder = new SppFrameDecoder();
        byte[] frame = SppFraming.Encode(FrameType.Satellites, First());
        Assert.Empty(decoder.Feed(frame.AsSpan(0, 8)));
        var packet = Assert.Single(decoder.Feed(frame.AsSpan(8)));
        Assert.Equal(PacketKind.Satellites, packet.Kind);
        transport.Emit(packet.Kind, packet.Data);
        transport.LoseConnection();
        transport.Emit(PacketKind.Satellites, Last());
        Assert.Empty(received);
        transport.Emit(PacketKind.Satellites, First());
        transport.Emit(PacketKind.Satellites, Last());
        Assert.Equal(4, Assert.Single(received).Satellites.Count);
    }
}

public class GeoGeometryTests
{
    [Theory]
    [InlineData(0, 0, 0, -1)]
    [InlineData(0, 90, 1, 0)]
    [InlineData(0, 180, 0, 1)]
    [InlineData(0, 270, -1, 0)]
    [InlineData(90, 120, 0, 0)]
    [InlineData(45, 0, 0, -.5)]
    public void ProjectsAzimuthAndElevationNorthUp(byte elevation, ushort azimuth, double x, double y)
    {
        var point = GeoGeometry.ProjectSatellite(new(1, elevation, azimuth, 30, true))!.Value;
        Assert.Equal(x, point.X, 8);
        Assert.Equal(y, point.Y, 8);
    }

    [Fact]
    public void DistanceHandlesIdenticalPointsAndDateLine()
    {
        Assert.Equal(0, GeoGeometry.DistanceMetres(47, 26, 47, 26));
        Assert.InRange(GeoGeometry.DistanceMetres(0, 0, 0, 1), 111000, 112000);
        Assert.InRange(GeoGeometry.DistanceMetres(0, 179.99, 0, -179.99), 2200, 2250);
    }

    [Fact]
    public void LocationRequiresValidCoordinatesAndRecentTimestamp()
    {
        var now = DateTimeOffset.UtcNow;
        var point = new DevicePosition(0, 0, null, now);
        Assert.True(point.IsValid);
        Assert.True(point.IsFresh(now));
        Assert.False(point.IsFresh(now.AddSeconds(31)));
        Assert.False(point.IsFresh(now.AddSeconds(-6)));
        Assert.False((point with { Latitude = double.NaN }).IsFresh(now));
        Assert.False((point with { Longitude = double.PositiveInfinity }).IsValid);
        Assert.False((point with { Latitude = 91 }).IsValid);
    }
}
