using SensorApp.Core.Protocol;

namespace SensorApp.Core.Services;

public enum ConnectionPhase { Disconnected, Scanning, Connecting, Synchronizing, Connected, Reconnecting, BluetoothOff, PermissionRequired, PairingRequired, Error }

// Owns one foreground connection loop. Stopping it cancels scans, commands and retries.
public sealed class SensorSession
{
    private readonly ISensorTransport transport;
    private readonly ISettingsStore store;
    private readonly SensorClient client;
    private readonly SemaphoreSlim lifecycle = new(1, 1);
    private CancellationTokenSource? runCancellation;
    private Task? runTask;
    private TaskCompletionSource<Exception?>? connectionLost;
    private bool initialized, manuallyDisconnected, resumeWanted, acceptData, positionInCurrentFix;

    public SensorSession(ISensorTransport transport, ISettingsStore store)
    {
        this.transport = transport;
        this.store = store;
        client = new SensorClient(transport);
        client.StateReceived += (_, state) => { if (acceptData) SetState(state); };
        client.PositionReceived += (_, position) =>
        {
            if (!acceptData) return;
            Position = position;
            LastPositionAt = DateTimeOffset.UtcNow;
            positionInCurrentFix = true;
            Notify();
        };
        client.ProtocolFault += (_, error) =>
        {
            connectionLost?.TrySetResult(error);
            if (!IsConnected) return;
            acceptData = false;
            LastError = error.Message;
            SetPhase(ConnectionPhase.Error);
        };
        client.SatellitesReceived += (_, sky) => { if (acceptData) { Sky = sky; Notify(); } };
        transport.Disconnected += (_, _) =>
        {
            connectionLost?.TrySetResult(null);
            if (!IsConnected) return;
            acceptData = false;
            SetPhase(Preferences.AutoReconnect ? ConnectionPhase.Reconnecting : ConnectionPhase.Disconnected);
        };
    }

    public event EventHandler? Changed;
    public AppSettings Preferences { get; private set; } = new();
    public ConnectionPhase Phase { get; private set; }
    public string? LastError { get; private set; }
    public SensorDevice? Device { get; private set; }
    public DeviceInfo? Info { get; private set; }
    public SensorSettings? DeviceSettings { get; private set; }
    public SensorState? State { get; private set; }
    public GpsPosition? Position { get; private set; }
    public SatelliteSnapshot? Sky { get; private set; }
    public bool HasFreshSky => IsConnected && Sky?.IsValid == true && DateTimeOffset.UtcNow - Sky.ReceivedAt < TimeSpan.FromSeconds(5);
    public bool SupportsSkyView => Info is { } info && (info.Capabilities & 4) != 0;
    public DateTimeOffset? LastStateAt { get; private set; }
    public DateTimeOffset? LastPositionAt { get; private set; }
    public bool IsConnected => Phase == ConnectionPhase.Connected;
    private int CurrentIntervalMs => DeviceSettings?.UpdateIntervalMs ?? Preferences.UpdateIntervalMs;
    public bool HasFreshPosition => IsConnected && positionInCurrentFix && State?.State == GpsState.FixAcquired &&
        State.Flags.HasFlag(StateFlags.LocationValid) && LastPositionAt is { } time &&
        DateTimeOffset.UtcNow - time < TimeSpan.FromMilliseconds(Math.Max(3000, CurrentIntervalMs * 2 + 1000));

    public async Task ResumeAsync(bool retry = false)
    {
        await lifecycle.WaitAsync();
        try
        {
            if (!initialized)
            {
                Preferences = await store.LoadAsync();
                if (Preferences.LastDeviceId is not null && Preferences.DeviceProtocolVersion != GpsProtocol.Version)
                {
                    Preferences.LastDeviceId = null;
                    Preferences.LastDeviceName = null;
                    await store.SaveAsync(Preferences);
                    LastError = "Conexiunea memorată folosea BLE. Împerechează și alege modulul HC-05.";
                }
                initialized = true;
                Notify();
            }
            if (retry) manuallyDisconnected = false;
            var target = Device ?? (Preferences.LastDeviceId is { } id
                ? new SensorDevice(id, Preferences.LastDeviceName ?? "GPS-Sensor") : null);
            if (runTask is { IsCompleted: false } || manuallyDisconnected || target is null) return;
            if (!retry && !Preferences.AutoReconnect && !resumeWanted) return;
            StartLoop(target);
            resumeWanted = false;
        }
        finally { lifecycle.Release(); }
    }

    public async Task<IReadOnlyList<SensorDevice>> ScanAsync(CancellationToken cancellationToken)
    {
        await lifecycle.WaitAsync(cancellationToken);
        try
        {
            await StopLoopAsync();
            manuallyDisconnected = true;
            LastError = null;
            SetPhase(ConnectionPhase.Scanning);
            if (!await transport.IsAvailableAsync())
            {
                SetPhase(ConnectionPhase.BluetoothOff);
                throw new IOException("Activează Bluetooth și verifică adaptorul Bluetooth Classic.");
            }
            var devices = await transport.GetPairedDevicesAsync(cancellationToken);
            SetPhase(ConnectionPhase.Disconnected);
            return devices;
        }
        catch (UnauthorizedAccessException ex)
        {
            LastError = ex.Message;
            SetPhase(ConnectionPhase.PermissionRequired);
            throw;
        }
        catch (OperationCanceledException)
        {
            SetPhase(ConnectionPhase.Disconnected);
            throw;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            if (Phase != ConnectionPhase.BluetoothOff) SetPhase(ConnectionPhase.Error);
            throw;
        }
        finally { lifecycle.Release(); }
    }

    public async Task ConnectAsync(SensorDevice device)
    {
        await lifecycle.WaitAsync();
        try
        {
            await StopLoopAsync();
            manuallyDisconnected = false;
            if (Device?.Id != device.Id)
            {
                Position = null;
                LastPositionAt = null;
            }
            StartLoop(device);
        }
        finally { lifecycle.Release(); }
    }

    public async Task SuspendAsync(bool manual = false)
    {
        await lifecycle.WaitAsync();
        try
        {
            resumeWanted = !manual && runTask is { IsCompleted: false } && !manuallyDisconnected;
            if (manual) manuallyDisconnected = true;
            await StopLoopAsync();
            SetPhase(ConnectionPhase.Disconnected);
        }
        finally { lifecycle.Release(); }
    }

    private void StartLoop(SensorDevice device)
    {
        runCancellation?.Dispose();
        runCancellation = new();
        Device = device;
        LastError = null;
        SetPhase(ConnectionPhase.Connecting);
        runTask = RunAsync(device, runCancellation.Token);
    }

    private async Task StopLoopAsync()
    {
        if (runCancellation is null) return;
        await runCancellation.CancelAsync();
        if (runTask is not null) await runTask;
        runTask = null;
        runCancellation.Dispose();
        runCancellation = null;
    }

    private async Task RunAsync(SensorDevice target, CancellationToken cancellationToken)
    {
        int failures = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            bool retryable = true;
            try
            {
                if (!await transport.IsAvailableAsync())
                {
                    SetPhase(ConnectionPhase.BluetoothOff);
                    throw new IOException("Bluetooth este oprit sau adaptorul Bluetooth Classic nu este disponibil.");
                }
                SetPhase(failures == 0 ? ConnectionPhase.Connecting : ConnectionPhase.Reconnecting);
                connectionLost = new(TaskCreationOptions.RunContinuationsAsynchronously);
                State = null;
                Sky = null;
                client.ResetSatelliteSnapshot();
                positionInCurrentFix = false;
                Info = null;
                DeviceSettings = null;
                LastStateAt = null;
                await transport.ConnectAsync(target, cancellationToken);
                acceptData = true;
                SetPhase(ConnectionPhase.Synchronizing);
                // STATE is the first command: HC-05 has no wired STATE pin, so the
                // first valid app frame establishes the firmware session/snapshot.
                SetState(GpsProtocol.ParseState((await client.SendAsync(GpsCommand.GetState, cancellationToken: cancellationToken)).Payload));
                Info = GpsProtocol.ParseInfo((await client.SendAsync(GpsCommand.GetInfo, cancellationToken: cancellationToken)).Payload);
                DeviceSettings = GpsProtocol.ParseSettings((await client.SendAsync(GpsCommand.GetSettings, cancellationToken: cancellationToken)).Payload);
                await ApplyDeviceSettingsAsync(Preferences.UpdateIntervalMs, Preferences.SearchTimeoutSeconds, cancellationToken);
                SetState(GpsProtocol.ParseState((await client.SendAsync(GpsCommand.GetState, cancellationToken: cancellationToken)).Payload));
                try { await client.SendAsync(GpsCommand.GetPosition, cancellationToken: cancellationToken); }
                catch (SensorCommandException ex) when (ex.Status == ResponseStatus.NoFix) { }
                if (connectionLost.Task.IsCompleted) throw new IOException("Senzorul s-a deconectat în timpul sincronizării.");
                Device = target;
                Preferences.LastDeviceId = target.Id;
                Preferences.LastDeviceName = target.Name;
                Preferences.DeviceProtocolVersion = GpsProtocol.Version;
                await store.SaveAsync(Preferences);
                LastError = null;
                failures = 0;
                SetPhase(ConnectionPhase.Connected);

                while (!connectionLost.Task.IsCompleted)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
                    var heartbeatLimit = TimeSpan.FromMilliseconds(Math.Max(5000, CurrentIntervalMs * 2 + 2000));
                    if (LastStateAt is not { } last || DateTimeOffset.UtcNow - last > heartbeatLimit)
                        throw new TimeoutException("Senzorul nu mai trimite starea GPS. Reconectare…");
                    if (DateTimeOffset.UtcNow - client.LastCommandAt >= TimeSpan.FromSeconds(8))
                        await client.SendAsync(GpsCommand.Ping, cancellationToken: cancellationToken);
                    Notify(); // Also ages the last fix when notifications stop.
                }
                throw await connectionLost.Task ?? new IOException("Conexiune pierdută. Senzorul va fi căutat din nou.");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                LastError = ex.Message;
                if (ex is UnauthorizedAccessException)
                {
                    retryable = false;
                    SetPhase(ConnectionPhase.PermissionRequired);
                }
                else if (ex is SensorPairingException)
                {
                    retryable = false;
                    SetPhase(ConnectionPhase.PairingRequired);
                }
                else if (ex is ProtocolVersionException)
                {
                    retryable = false;
                    SetPhase(ConnectionPhase.Error);
                }
                else if (Phase != ConnectionPhase.BluetoothOff) SetPhase(ConnectionPhase.Error);
            }
            finally
            {
                acceptData = false;
                await transport.DisconnectAsync();
            }
            if (!retryable || !Preferences.AutoReconnect || cancellationToken.IsCancellationRequested) break;
            if (Phase != ConnectionPhase.BluetoothOff) SetPhase(ConnectionPhase.Reconnecting);
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Min(15, 2 + ++failures * 2)), cancellationToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    public async Task ControlAsync(GpsCommand command)
    {
        if (!IsConnected) throw new IOException("Conectează mai întâi senzorul.");
        if (command is not (GpsCommand.Start or GpsCommand.Stop or GpsCommand.Restart))
            throw new ArgumentOutOfRangeException(nameof(command));
        var token = runCancellation?.Token ?? CancellationToken.None;
        await client.SendAsync(command, cancellationToken: token);
        SetState(GpsProtocol.ParseState((await client.SendAsync(GpsCommand.GetState, cancellationToken: token)).Payload));
    }

    public async Task SavePreferencesAsync(bool autoReconnect, int intervalMs, int searchSeconds)
    {
        var preferences = new AppSettings
        {
            LastDeviceId = Preferences.LastDeviceId, LastDeviceName = Preferences.LastDeviceName,
            DeviceProtocolVersion = Preferences.DeviceProtocolVersion,
            PhoneLocationEnabled = Preferences.PhoneLocationEnabled,
            AutoReconnect = autoReconnect, UpdateIntervalMs = intervalMs, SearchTimeoutSeconds = searchSeconds
        };
        preferences.Validate();
        if (IsConnected)
            await ApplyDeviceSettingsAsync(intervalMs, searchSeconds, runCancellation?.Token ?? CancellationToken.None);
        await store.SaveAsync(preferences);
        Preferences = preferences;
        Notify();
    }

    private async Task ApplyDeviceSettingsAsync(int intervalMs, int searchSeconds, CancellationToken token)
    {
        await client.SendAsync(GpsCommand.SetUpdateInterval, GpsProtocol.UInt16Payload((ushort)intervalMs), token);
        if (DeviceSettings is { } current) DeviceSettings = current with { UpdateIntervalMs = (ushort)intervalMs };
        await client.SendAsync(GpsCommand.SetSearchTimeout, GpsProtocol.UInt16Payload((ushort)searchSeconds), token);
        if (DeviceSettings is { } updated) DeviceSettings = updated with { SearchTimeoutSeconds = (ushort)searchSeconds };
        DeviceSettings = GpsProtocol.ParseSettings((await client.SendAsync(GpsCommand.GetSettings, cancellationToken: token)).Payload);
    }

    public async Task SetPhoneLocationEnabledAsync(bool enabled)
    {
        Preferences.PhoneLocationEnabled = enabled;
        await store.SaveAsync(Preferences);
        Notify();
    }

    private void SetState(SensorState state)
    {
        State = state;
        if (state.State != GpsState.FixAcquired || !state.Flags.HasFlag(StateFlags.LocationValid))
            positionInCurrentFix = false;
        LastStateAt = DateTimeOffset.UtcNow;
        Notify();
    }

    private void SetPhase(ConnectionPhase phase) { Phase = phase; Notify(); }
    private void Notify() => Changed?.Invoke(this, EventArgs.Empty);
}
