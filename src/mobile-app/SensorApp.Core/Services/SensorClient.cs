using SensorApp.Core.Protocol;

namespace SensorApp.Core.Services;

public sealed class SensorClient : IDisposable
{
    private readonly ISensorTransport transport;
    private readonly SemaphoreSlim commandGate = new(1, 1);
    private readonly object sync = new();
    private PendingCommand? pending;
    private byte sequence;

    public SensorClient(ISensorTransport transport)
    {
        this.transport = transport;
        transport.PacketReceived += OnPacket;
        transport.Disconnected += OnDisconnected;
    }

    public event EventHandler<SensorState>? StateReceived;
    public event EventHandler<GpsPosition>? PositionReceived;
    public event EventHandler<Exception>? ProtocolFault;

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
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                await transport.WriteAsync(packet, timeout.Token);
                var response = await request.Completion.Task.WaitAsync(timeout.Token);
                if (response.Status != ResponseStatus.Ok)
                    throw new SensorCommandException(command, response.Status);
                return response;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"Senzorul nu a răspuns la {command} în 2 secunde.");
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
