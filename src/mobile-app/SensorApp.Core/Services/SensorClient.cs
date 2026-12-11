using SensorApp.Core.Protocol;

namespace SensorApp.Core.Services;

public sealed class SensorClient : IDisposable
{
    public const int MaxAttempts = 4;
    public static readonly TimeSpan ResponseTimeout = TimeSpan.FromMilliseconds(600);
    private readonly ISensorTransport transport;
    private readonly SemaphoreSlim commandGate = new(1, 1);
    private readonly object sync = new();
    private PendingCommand? pending;
    private byte sequence;
    private readonly SatelliteSnapshotAssembler sky = new();

    public SensorClient(ISensorTransport transport)
    {
        this.transport = transport;
        transport.PacketReceived += OnPacket;
        transport.Disconnected += OnDisconnected;
    }

    public event EventHandler<SensorState>? StateReceived;
    public event EventHandler<GpsPosition>? PositionReceived;
    public event EventHandler<Exception>? ProtocolFault;
    public event EventHandler<SatelliteSnapshot>? SatellitesReceived;
    public DateTimeOffset LastCommandAt { get; private set; }
    public void ResetSatelliteSnapshot() { lock (sync) sky.Reset(); }

    public async Task<CommandResponse> SendAsync(GpsCommand command, byte[]? payload = null,
        CancellationToken cancellationToken = default)
    {
        await commandGate.WaitAsync(cancellationToken);
        try
        {
            var request = new PendingCommand(command, unchecked(++sequence),
                new(TaskCreationOptions.RunContinuationsAsynchronously));
            byte[] packet = GpsProtocol.Encode(command, request.Sequence, payload ?? []);
            lock (sync) pending = request;
            try
            {
                for (int attempt = 0; attempt < MaxAttempts; attempt++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeout.CancelAfter(ResponseTimeout);
                    try
                    {
                        if (!request.Completion.Task.IsCompleted)
                        {
                            LastCommandAt = DateTimeOffset.UtcNow;
                            await transport.WriteAsync(packet, timeout.Token);
                        }
                        var response = await request.Completion.Task.WaitAsync(timeout.Token);
                        // The first copy may have executed even if its response was lost.
                        bool repeatedControl = attempt > 0 && command is (GpsCommand.Start or GpsCommand.Stop)
                            && response.Status == ResponseStatus.InvalidState;
                        if (response.Status != ResponseStatus.Ok && !repeatedControl)
                            throw new SensorCommandException(command, response.Status);
                        return repeatedControl ? response with { Status = ResponseStatus.Ok } : response;
                    }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { }
                }
                throw new TimeoutException("Senzorul nu a răspuns după 4 încercări. Verifică alimentarea și firmware-ul SPP v2.");
            }
            finally { lock (sync) pending = null; }
        }
        finally { commandGate.Release(); }
    }

    private void OnPacket(object? sender, SensorPacket packet)
    {
        try
        {
            switch (packet.Kind)
            {
                case PacketKind.Response:
                    var response = GpsProtocol.ParseResponse(packet.Data);
                    lock (sync)
                        if (pending is { } p && p.Command == response.Command && p.Sequence == response.Sequence)
                            p.Completion.TrySetResult(response);
                    break;
                case PacketKind.State:
                    StateReceived?.Invoke(this, GpsProtocol.ParseState(packet.Data));
                    break;
                case PacketKind.Position:
                    PositionReceived?.Invoke(this, GpsProtocol.ParsePosition(packet.Data));
                    break;
                case PacketKind.Satellites:
                    SatelliteSnapshot? snapshot;
                    lock (sync) snapshot = sky.Accept(packet.Data, DateTimeOffset.UtcNow);
                    if (snapshot is not null) SatellitesReceived?.Invoke(this, snapshot);
                    break;
            }
        }
        catch (InvalidDataException ex)
        {
            lock (sync) pending?.Completion.TrySetException(ex);
            ProtocolFault?.Invoke(this, ex);
        }
    }

    private void OnDisconnected(object? sender, EventArgs e)
    {
        ResetSatelliteSnapshot();
        lock (sync) pending?.Completion.TrySetException(new IOException("Conexiunea Bluetooth s-a întrerupt."));
    }

    public void Dispose()
    {
        transport.PacketReceived -= OnPacket;
        transport.Disconnected -= OnDisconnected;
        OnDisconnected(this, EventArgs.Empty);
    }

    private sealed record PendingCommand(GpsCommand Command, byte Sequence, TaskCompletionSource<CommandResponse> Completion);
}
