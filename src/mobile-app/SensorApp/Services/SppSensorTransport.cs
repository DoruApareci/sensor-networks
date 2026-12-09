using InTheHand.Net;
using InTheHand.Net.Bluetooth;
using InTheHand.Net.Sockets;
using SensorApp.Core.Protocol;
using SensorApp.Core.Services;

namespace SensorApp.Services;

public sealed class SppSensorTransport : ISensorTransport
{
    private BluetoothClient? client;
    private Stream? stream;
    private CancellationTokenSource? readCancellation;
    private Task? readTask;

    public event EventHandler<SensorPacket>? PacketReceived;
    public event EventHandler? Disconnected;

    public async Task<bool> IsAvailableAsync()
    {
#if ANDROID
        var permission = await MainThread.InvokeOnMainThreadAsync(Permissions.RequestAsync<BluetoothPermissions>);
        if (permission != PermissionStatus.Granted)
            throw new UnauthorizedAccessException("Permite accesul la dispozitivele din apropiere în setările aplicației, apoi reîncearcă.");
#endif
        return await Task.Run(() =>
        {
            try { return BluetoothRadio.Default.Mode != RadioMode.PowerOff; }
            catch (PlatformNotSupportedException) { return false; }
        });
    }

    public Task<IReadOnlyList<SensorDevice>> GetPairedDevicesAsync(CancellationToken cancellationToken) => Task.Run(() =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var lookup = new BluetoothClient();
        var devices = lookup.PairedDevices.Select(d => new SensorDevice(d.DeviceAddress.ToString("C"),
                string.IsNullOrWhiteSpace(d.DeviceName) ? "Dispozitiv Bluetooth" : d.DeviceName))
            .OrderBy(d => d.Name).ToArray();
        cancellationToken.ThrowIfCancellationRequested();
        return (IReadOnlyList<SensorDevice>)devices;
    }, cancellationToken);

    public async Task ConnectAsync(SensorDevice selected, CancellationToken cancellationToken)
    {
        BluetoothAddress address;
        try { address = BluetoothAddress.Parse(selected.Id); }
        catch (Exception ex) when (ex is FormatException or ArgumentException) { throw new SensorPairingException(); }
        var connecting = new BluetoothClient { Authenticate = true };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        CancellationToken connectionToken = timeout.Token;
        // Android's provider calls a blocking connect. Closing its socket interrupts it.
        using var interrupt = timeout.Token.Register(() => Close(connecting));
        var connectTask = Task.Run(async () =>
        {
            connectionToken.ThrowIfCancellationRequested();
            if (!connecting.PairedDevices.Any(d => d.DeviceAddress.Equals(address))) throw new SensorPairingException();
            connectionToken.ThrowIfCancellationRequested();
            await connecting.ConnectAsync(address, GpsProtocol.SerialPortService);
            if (!connecting.Connected) throw new IOException("Nu pot conecta HC-05. Verifică alimentarea și distanța.");
        }, connectionToken);
        try
        {
            await connectTask.WaitAsync(timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            stream = connecting.GetStream() ?? throw new IOException("Modulul nu oferă un flux serial SPP.");
            client = connecting;
            readCancellation = new();
            Stream connectedStream = stream;
            CancellationToken readToken = readCancellation.Token;
            readTask = Task.Run(() => ReadAsync(connectedStream, readToken));
        }
        catch
        {
            Close(connecting);
            _ = connectTask.ContinueWith(task =>
            {
                _ = task.Exception;
                Close(connecting);
                connecting.Dispose();
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            cancellationToken.ThrowIfCancellationRequested();
            if (timeout.IsCancellationRequested) throw new TimeoutException("HC-05 nu s-a conectat în 15 secunde.");
            throw;
        }
    }

    private async Task ReadAsync(Stream connectedStream, CancellationToken token)
    {
        var decoder = new SppFrameDecoder();
        byte[] bytes = new byte[256];
        try
        {
            while (!token.IsCancellationRequested)
            {
                // Use the array overload: the Android provider overrides this overload.
                int count = await connectedStream.ReadAsync(bytes, 0, bytes.Length, token);
                if (count == 0) throw new EndOfStreamException("HC-05 a închis conexiunea.");
                foreach (var packet in decoder.Feed(bytes.AsSpan(0, count)))
                    if (!token.IsCancellationRequested) PacketReceived?.Invoke(this, packet);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            if (!token.IsCancellationRequested) Disconnected?.Invoke(this, EventArgs.Empty);
        }
    }

    public async Task WriteAsync(byte[] command, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var active = client;
        var output = stream;
        if (active is null || output is null) throw new IOException("Senzorul nu este conectat.");
        byte[] frame = SppFraming.Encode(FrameType.Command, command);
        try
        {
            await output.WriteAsync(frame, 0, frame.Length, cancellationToken).WaitAsync(cancellationToken);
        }
        catch
        {
            // A stalled native write must finish before another frame can be sent.
            Close(active);
            Disconnected?.Invoke(this, EventArgs.Empty);
            throw;
        }
    }

    public async Task DisconnectAsync()
    {
        var closing = client;
        var input = stream;
        var cancellation = readCancellation;
        var reading = readTask;
        client = null;
        stream = null;
        readCancellation = null;
        readTask = null;
        if (cancellation is not null) await cancellation.CancelAsync();
        if (closing is not null) Close(closing);
        try { input?.Dispose(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        if (reading is not null)
        {
            try { await reading.WaitAsync(TimeSpan.FromSeconds(2)); }
            catch (TimeoutException ex) { System.Diagnostics.Debug.WriteLine(ex); }
        }
        closing?.Dispose();
        cancellation?.Dispose();
    }

    private static void Close(BluetoothClient device)
    {
        try { device.Close(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }
}
