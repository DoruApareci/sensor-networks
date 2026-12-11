namespace SensorApp.Core.Services;

public sealed record SensorDevice(string Id, string Name);
public enum PacketKind { Response, State, Position, Satellites }
public sealed record SensorPacket(PacketKind Kind, byte[] Data);

public interface ISensorTransport
{
    event EventHandler<SensorPacket>? PacketReceived;
    event EventHandler? Disconnected;
    Task<bool> IsAvailableAsync();
    Task<IReadOnlyList<SensorDevice>> GetPairedDevicesAsync(CancellationToken cancellationToken);
    Task ConnectAsync(SensorDevice device, CancellationToken cancellationToken);
    Task WriteAsync(byte[] command, CancellationToken cancellationToken);
    Task DisconnectAsync();
}

public sealed class SensorPairingException() : IOException("Împerechează HC-05 în setările Bluetooth, apoi alege-l în aplicație.");
