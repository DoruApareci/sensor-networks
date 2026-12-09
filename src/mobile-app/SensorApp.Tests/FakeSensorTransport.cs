using SensorApp.Core.Protocol;
using SensorApp.Core.Services;

namespace SensorApp.Tests;

internal sealed class FakeSensorTransport : ISensorTransport
{
    public event EventHandler<SensorPacket>? PacketReceived;
    public event EventHandler? Disconnected;
    public bool RespondAutomatically { get; set; } = true;
    public byte ProtocolVersion { get; set; } = GpsProtocol.Version;
    public ResponseStatus PositionStatus { get; set; } = ResponseStatus.Ok;
    public int ConnectionCount { get; private set; }
    public int DeviceListRequests { get; private set; }
    public Action<byte[]>? CommandWritten { get; set; }
    public Exception? ConnectFailure { get; set; }
    public List<SensorDevice> Devices { get; } = [new("other", "Other GPS"), new("mine", "GPS-Sensor-A1B2")];
    public List<byte[]> Written { get; } = [];
    public SensorDevice? ConnectedDevice { get; private set; }
    public SensorSettings Settings { get; private set; } = new(1000, 300, true);
    public byte[] State { get; } = [4, 0, 0x1f, 8, 125, 0, 255, 0, 0, 0, 0, 0, 60, 0, 0, 0];
    public Task<bool> IsAvailableAsync() => Task.FromResult(true);
    public Task<IReadOnlyList<SensorDevice>> GetPairedDevicesAsync(CancellationToken cancellationToken)
    {
        DeviceListRequests++;
        return Task.FromResult<IReadOnlyList<SensorDevice>>(Devices);
    }
    public Task ConnectAsync(SensorDevice device, CancellationToken cancellationToken)
    {
        ConnectedDevice = device;
        ConnectionCount++;
        if (ConnectFailure is not null) throw ConnectFailure;
        return Task.CompletedTask;
    }
    public Task DisconnectAsync() { ConnectedDevice = null; return Task.CompletedTask; }
    public void LoseConnection() => Disconnected?.Invoke(this, EventArgs.Empty);
    public void Emit(PacketKind kind, byte[] bytes) => PacketReceived?.Invoke(this, new(kind, bytes));

    public Task WriteAsync(byte[] command, CancellationToken cancellationToken)
    {
        Written.Add(command);
        CommandWritten?.Invoke(command);
        if (!RespondAutomatically) return Task.CompletedTask;
        var kind = (GpsCommand)command[0];
        byte[] payload = kind switch
        {
            GpsCommand.GetInfo => [ProtocolVersion, 0, 2, 0, 5, 0, 0, 0],
            GpsCommand.GetState => State.ToArray(),
            GpsCommand.GetSettings => [.. GpsProtocol.UInt16Payload(Settings.UpdateIntervalMs), .. GpsProtocol.UInt16Payload(Settings.SearchTimeoutSeconds), 1],
            GpsCommand.Ping => command[2..],
            _ => []
        };
        if (kind == GpsCommand.SetUpdateInterval) Settings = Settings with { UpdateIntervalMs = BitConverter.ToUInt16(command, 2) };
        if (kind == GpsCommand.SetSearchTimeout) Settings = Settings with { SearchTimeoutSeconds = BitConverter.ToUInt16(command, 2) };
        if (kind == GpsCommand.GetPosition && PositionStatus == ResponseStatus.Ok) Emit(PacketKind.Position, new byte[20]);
        byte status = kind == GpsCommand.GetPosition ? (byte)PositionStatus : (byte)0;
        Emit(PacketKind.Response, [command[0], command[1], status, .. payload]);
        return Task.CompletedTask;
    }
}

internal sealed class MemorySettingsStore : ISettingsStore
{
    public AppSettings Value { get; set; } = new();
    public int Saves { get; private set; }
    public Task<AppSettings> LoadAsync() => Task.FromResult(Value);
    public Task SaveAsync(AppSettings settings) { Value = settings; Saves++; return Task.CompletedTask; }
}
