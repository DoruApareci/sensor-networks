using SensorApp.Core.Protocol;
using SensorApp.Core.Services;
using Xunit;

namespace SensorApp.Tests;

public class ConnectionTests
{
    [Fact]
    public async Task CorrelatesBothSequenceAndCommandAndSerializesWrites()
    {
        var transport = new FakeSensorTransport { RespondAutomatically = false };
        using var client = new SensorClient(transport);
        var first = client.SendAsync(GpsCommand.Ping, [42]);
        var second = client.SendAsync(GpsCommand.GetInfo);
        Assert.Single(transport.Written);
        byte seq = transport.Written[0][1];
        transport.Emit(PacketKind.Response, [(byte)GpsCommand.GetInfo, seq, 0]);
        transport.Emit(PacketKind.Response, [(byte)GpsCommand.Ping, unchecked((byte)(seq + 1)), 0]);
        Assert.False(first.IsCompleted);
        transport.Emit(PacketKind.Response, [(byte)GpsCommand.Ping, seq, 0, 42]);
        Assert.Equal(new byte[] { 42 }, (await first).Payload);
        await WaitUntilAsync(() => transport.Written.Count == 2);
        byte secondSeq = transport.Written[1][1];
        transport.Emit(PacketKind.Response, [(byte)GpsCommand.GetInfo, secondSeq, 0, 1, 0, 1, 0, 1, 0, 0, 0]);
        Assert.Equal(GpsCommand.GetInfo, (await second).Command);
    }

    [Fact]
    public async Task PendingCommandFailsImmediatelyOnDisconnectAndNextCommandStillWorks()
    {
        var transport = new FakeSensorTransport { RespondAutomatically = false };
        using var client = new SensorClient(transport);
        var pending = client.SendAsync(GpsCommand.GetState);
        transport.LoseConnection();
        await Assert.ThrowsAsync<IOException>(() => pending);
        transport.RespondAutomatically = true;
        Assert.Equal(ResponseStatus.Ok, (await client.SendAsync(GpsCommand.Ping)).Status);
    }

    [Fact]
    public async Task CommandTimeoutAndCancellationReleaseTheQueue()
    {
        var transport = new FakeSensorTransport { RespondAutomatically = false };
        using var client = new SensorClient(transport);
        await Assert.ThrowsAsync<TimeoutException>(() => client.SendAsync(GpsCommand.GetState));
        using var cancellation = new CancellationTokenSource();
        var pending = client.SendAsync(GpsCommand.GetState, cancellationToken: cancellation.Token);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        transport.RespondAutomatically = true;
        await client.SendAsync(GpsCommand.Ping);
    }

    [Fact]
    public async Task SavedSensorIsSelectedByIdSettingsReappliedAndLostFixIsStale()
    {
        var transport = new FakeSensorTransport();
        var store = new MemorySettingsStore { Value = new() { LastDeviceId = "mine", UpdateIntervalMs = 500, SearchTimeoutSeconds = 120 } };
        var session = new SensorSession(transport, store);
        await session.ResumeAsync();
        await WaitUntilAsync(() => session.IsConnected);
        Assert.Equal("mine", transport.ConnectedDevice?.Id);
        Assert.Equal((ushort)500, transport.Settings.UpdateIntervalMs);
        Assert.Equal((ushort)120, transport.Settings.SearchTimeoutSeconds);
        Assert.True(session.HasFreshPosition); // (0,0) is a valid coordinate, not a missing value.
        transport.State[0] = (byte)GpsState.FixLost;
        transport.State[2] = (byte)(StateFlags.GpsPowered | StateFlags.GpsData);
        transport.Emit(PacketKind.State, transport.State);
        Assert.False(session.HasFreshPosition);
        Assert.NotNull(session.Position);
        transport.State[0] = (byte)GpsState.FixAcquired;
        transport.State[2] = (byte)(StateFlags.GpsPowered | StateFlags.GpsData | StateFlags.LocationValid);
        transport.Emit(PacketKind.State, transport.State);
        Assert.False(session.HasFreshPosition); // A new fix needs a new position, never the previous fix's coordinates.
        transport.Emit(PacketKind.Position, new byte[20]);
        Assert.True(session.HasFreshPosition);
        await session.SuspendAsync(manual: true);
        await session.ResumeAsync();
        Assert.Equal(ConnectionPhase.Disconnected, session.Phase);
        Assert.Equal(1, transport.ConnectionCount);
    }

    [Fact]
    public async Task ReconnectsAfterLinkLossAndSuspensionStopsLoop()
    {
        var transport = new FakeSensorTransport();
        var session = new SensorSession(transport, new MemorySettingsStore());
        await session.ConnectAsync(new("mine", "GPS-Sensor-A1B2"));
        await WaitUntilAsync(() => session.IsConnected);
        transport.LoseConnection();
        Assert.False(session.HasFreshPosition);
        await WaitUntilAsync(() => transport.ConnectionCount >= 2 && session.IsConnected, 8000);
        await session.SuspendAsync();
        Assert.False(session.HasFreshPosition);
        await session.ResumeAsync();
        await WaitUntilAsync(() => session.IsConnected);
        Assert.Equal(3, transport.ConnectionCount);
        await session.SuspendAsync(manual: true);
    }

    [Fact]
    public async Task SearchingWithoutFixIsConnectedAndMalformedDataMakesPositionStale()
    {
        var transport = new FakeSensorTransport { PositionStatus = ResponseStatus.NoFix };
        transport.State[0] = (byte)GpsState.Searching;
        transport.State[2] = (byte)(StateFlags.GpsPowered | StateFlags.GpsData);
        var session = new SensorSession(transport, new MemorySettingsStore());
        await session.ConnectAsync(new("mine", "GPS-Sensor-A1B2"));
        await WaitUntilAsync(() => session.IsConnected);
        Assert.Equal(GpsState.Searching, session.State?.State);
        Assert.Null(session.Position);
        Assert.False(session.HasFreshPosition);
        transport.Emit(PacketKind.State, [0]);
        Assert.Equal(ConnectionPhase.Error, session.Phase);
        await session.SuspendAsync(manual: true);
    }

    [Fact]
    public async Task IncompatibleFirmwareIsNotRememberedOrRetried()
    {
        var transport = new FakeSensorTransport { ProtocolVersion = 2 };
        var store = new MemorySettingsStore();
        var session = new SensorSession(transport, store);
        await session.ConnectAsync(new("mine", "GPS-Sensor-A1B2"));
        await WaitUntilAsync(() => session.Phase == ConnectionPhase.Error);
        Assert.Null(session.Preferences.LastDeviceId);
        Assert.Equal(0, store.Saves);
        Assert.Contains("incompatibil", session.LastError);
        await session.SuspendAsync(manual: true);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 2500)
    {
        using var timeout = new CancellationTokenSource(timeoutMs);
        while (!condition()) await Task.Delay(10, timeout.Token);
    }
}
