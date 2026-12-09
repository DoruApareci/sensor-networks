using InTheHand.Bluetooth;
using SensorApp.Core.Protocol;
using SensorApp.Core.Services;

namespace SensorApp.Services;

public sealed class BleSensorTransport : ISensorTransport
{
    private readonly Dictionary<string, BluetoothDevice> discovered = new(StringComparer.OrdinalIgnoreCase);
    private readonly object scanSync = new();
    private BluetoothDevice? device;
    private GattCharacteristic? command, response, state, position;

    public event EventHandler<SensorPacket>? PacketReceived;
    public event EventHandler? Disconnected;

    public async Task<bool> IsAvailableAsync()
    {
#if ANDROID
        var permission = await MainThread.InvokeOnMainThreadAsync(Permissions.RequestAsync<BluetoothPermissions>);
        if (permission != PermissionStatus.Granted)
            throw new UnauthorizedAccessException("Permite accesul la dispozitivele din apropiere în setările aplicației, apoi reîncearcă.");
        if (!OperatingSystem.IsAndroidVersionAtLeast(31))
        {
            var manager = (Android.Locations.LocationManager?)Android.App.Application.Context.GetSystemService(Android.Content.Context.LocationService);
            if (manager is null || (!manager.IsProviderEnabled(Android.Locations.LocationManager.GpsProvider) &&
                !manager.IsProviderEnabled(Android.Locations.LocationManager.NetworkProvider)))
                throw new IOException("Android 7–11 cere serviciul Locație activ pentru scanare BLE. Poziția afișată vine de la Arduino.");
        }
#endif
        return await Bluetooth.GetAvailabilityAsync();
    }

    public async Task<IReadOnlyList<SensorDevice>> ScanAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var results = new Dictionary<string, SensorDevice>(StringComparer.OrdinalIgnoreCase);
        lock (scanSync)
        {
            foreach (var old in discovered.Values) if (!ReferenceEquals(old, device)) old.Dispose();
            discovered.Clear();
        }
        void Received(object? sender, BluetoothAdvertisingEvent advertisement)
        {
            // Some library providers ignore scan filters; enforce the service UUID here too.
            if (!advertisement.Uuids.Any(uuid => (Guid)uuid == GpsProtocol.Service)) return;
            var found = advertisement.Device;
            lock (scanSync)
            {
                string name = string.IsNullOrWhiteSpace(advertisement.Name) ? "GPS-Sensor" : advertisement.Name;
                results[found.Id] = new(found.Id, name);
                if (!discovered.TryGetValue(found.Id, out var existing)) discovered[found.Id] = found;
                else if (!ReferenceEquals(existing, found)) found.Dispose();
            }
        }

        var options = new BluetoothLEScanOptions();
        var filter = new BluetoothLEScanFilter();
        filter.Services.Add(GpsProtocol.Service);
        options.Filters.Add(filter);
        BluetoothLEScan? scan = null;
        Bluetooth.AdvertisementReceived += Received;
        try
        {
            scan = await Bluetooth.RequestLEScanAsync(options);
            await Task.Delay(TimeSpan.FromSeconds(8), cancellationToken);
            lock (scanSync) return results.Values.OrderBy(d => d.Name).ToArray();
        }
        finally
        {
            Bluetooth.AdvertisementReceived -= Received;
            scan?.Stop();
        }
    }

    public async Task ConnectAsync(SensorDevice selected, CancellationToken cancellationToken)
    {
        lock (scanSync)
            device = discovered.GetValueOrDefault(selected.Id)
                ?? throw new IOException("Senzorul nu mai este în lista scanată. Caută din nou.");
        var connecting = device;
        connecting.GattServerDisconnected += OnDisconnected;
        try
        {
            var connectTask = connecting.Gatt.ConnectAsync();
            try { await connectTask.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken); }
            catch
            {
                // Native GATT APIs cannot always cancel an in-flight connection.
                _ = connectTask.ContinueWith(task =>
                {
                    _ = task.Exception;
                    try { connecting.Gatt.Disconnect(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                throw;
            }
            var service = await connecting.Gatt.GetPrimaryServiceAsync(GpsProtocol.Service)
                .WaitAsync(TimeSpan.FromSeconds(10), cancellationToken)
                ?? throw new IOException("Serviciul GPS lipsește. Verifică firmware-ul Arduino.");
            async Task<GattCharacteristic> Characteristic(Guid id) =>
                await service.GetCharacteristicAsync(id).WaitAsync(TimeSpan.FromSeconds(10), cancellationToken)
                    ?? throw new IOException($"Caracteristică GPS lipsă: {id}.");

            command = await Characteristic(GpsProtocol.Command);
            response = await Characteristic(GpsProtocol.Response);
            state = await Characteristic(GpsProtocol.State);
            position = await Characteristic(GpsProtocol.Position);
            response.CharacteristicValueChanged += OnResponse;
            state.CharacteristicValueChanged += OnState;
            position.CharacteristicValueChanged += OnPosition;
            // Subscribe to responses first so every subsequent command can be correlated.
            await response.StartNotificationsAsync().WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            await state.StartNotificationsAsync().WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            await position.StartNotificationsAsync().WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
        }
        catch { await DisconnectAsync(); throw; }
    }

    public async Task WriteAsync(byte[] packet, CancellationToken cancellationToken)
    {
        if (command is null || device?.Gatt.IsConnected != true)
            throw new IOException("Senzorul nu este conectat.");
        await command.WriteValueWithResponseAsync(packet).WaitAsync(cancellationToken);
    }

    private void OnResponse(object? sender, GattCharacteristicValueChangedEventArgs e) => Publish(PacketKind.Response, e);
    private void OnState(object? sender, GattCharacteristicValueChangedEventArgs e) => Publish(PacketKind.State, e);
    private void OnPosition(object? sender, GattCharacteristicValueChangedEventArgs e) => Publish(PacketKind.Position, e);
    private void Publish(PacketKind kind, GattCharacteristicValueChangedEventArgs e)
    {
        if (e.Error is not null) { Disconnected?.Invoke(this, EventArgs.Empty); return; }
        if (e.Value is { } value) PacketReceived?.Invoke(this, new(kind, value.ToArray()));
    }

    private void OnDisconnected(object? sender, EventArgs e) => Disconnected?.Invoke(this, EventArgs.Empty);

    public Task DisconnectAsync()
    {
        if (response is not null) response.CharacteristicValueChanged -= OnResponse;
        if (state is not null) state.CharacteristicValueChanged -= OnState;
        if (position is not null) position.CharacteristicValueChanged -= OnPosition;
        var closing = device;
        device = null;
        command = response = state = position = null;
        if (closing is not null)
        {
            string id = closing.Id;
            closing.GattServerDisconnected -= OnDisconnected;
            try { closing.Gatt.Disconnect(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            closing.Dispose();
            lock (scanSync) discovered.Remove(id);
        }
        return Task.CompletedTask;
    }
}
