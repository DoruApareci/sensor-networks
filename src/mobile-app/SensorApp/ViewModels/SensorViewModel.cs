using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SensorApp.Core.Protocol;
using SensorApp.Core.Services;
using SensorApp.Services;

namespace SensorApp.ViewModels;

public partial class SensorViewModel : ObservableObject
{
    private readonly SensorSession session;
    private readonly PhoneLocationService phoneLocation;
    private bool settingsLoaded;
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNotice))] public partial string Notice { get; set; } = "";
    [ObservableProperty] public partial SensorDevice? SelectedDevice { get; set; }
    [ObservableProperty] public partial PermissionStatus BluetoothPermission { get; set; } = PermissionStatus.Unknown;
    [ObservableProperty] public partial PermissionStatus LocationPermission { get; set; } = PermissionStatus.Unknown;
    [ObservableProperty] public partial bool AutoReconnect { get; set; } = true;
    [ObservableProperty] public partial string UpdateIntervalText { get; set; } = "1000";
    [ObservableProperty] public partial string SearchTimeoutText { get; set; } = "300";

    public SensorViewModel(SensorSession session, PhoneLocationService phoneLocation)
    {
        this.session = session;
        this.phoneLocation = phoneLocation;
        session.Changed += (_, _) => MainThread.BeginInvokeOnMainThread(Refresh);
        phoneLocation.Changed += (_, _) => MainThread.BeginInvokeOnMainThread(Refresh);
    }

    public ObservableCollection<SensorDevice> Devices { get; } = [];
    public bool HasNotice => !string.IsNullOrWhiteSpace(Notice);
    public bool IsConnected => session.IsConnected;
    public bool IsFresh => session.HasFreshPosition;
    public bool HasPosition => session.Position is not null;
    public bool IsScanning => session.Phase == ConnectionPhase.Scanning;
    public GpsPosition? MapPosition => session.Position;
    public DevicePosition? PhonePosition => session.Preferences.PhoneLocationEnabled ? phoneLocation.Position : null;
    public bool IsPhoneFresh => session.Preferences.PhoneLocationEnabled && phoneLocation.IsFresh;
    public string PhoneStatus => session.Preferences.PhoneLocationEnabled ? phoneLocation.Status : "Locație dezactivată";
    public SatelliteSnapshot? Sky => session.HasFreshSky ? session.Sky : null;
    public string SkySummary => Sky is { } sky
        ? sky.UsedIdsKnown ? $"{sky.Satellites.Count(s => s.UsedInFix == true)} utilizați · {sky.VisibleCount} vizibili" : $"{sky.VisibleCount} vizibili"
        : "";
    public string SkyEmptyText => IsConnected && !session.SupportsSkyView ? "Actualizează firmware-ul" : "Aștept date sateliți";
    public string DeviceId => session.Device?.Id ?? "—";
    public string SelectedDeviceName => SelectedDevice?.Name ?? "Alege un dispozitiv";
    public string FirmwareVersion => session.Info?.Firmware ?? "—";
    public string Uptime => session.State is { } state ? TimeSpan.FromSeconds(state.UptimeSeconds).ToString(@"hh\:mm\:ss") : "—";
    public bool ShowDeviceChoice => !IsConnected && !IsConnecting;
    public bool ShowConnecting => IsConnecting && !IsScanning;
    public bool ShowDeviceDetails => IsConnected;
    public int DeviceStep => IsConnected ? 3 : IsConnecting && !IsScanning ? 2 : 1;
    public Color StepConnectionColor => DeviceStep >= 2 ? Color.FromArgb("#2563EB") : Color.FromArgb("#E8ECF2");
    public Color StepDetailsColor => DeviceStep >= 3 ? Color.FromArgb("#2563EB") : Color.FromArgb("#E8ECF2");
    public Color StepConnectionTextColor => DeviceStep >= 2 ? Colors.White : Color.FromArgb("#64748B");
    public Color StepDetailsTextColor => DeviceStep >= 3 ? Colors.White : Color.FromArgb("#64748B");
    public bool CanConnectSelected => SelectedDevice is not null && !IsBusy && !IsConnecting && !IsConnected;
    public bool CanEditPermissions => !IsBusy;
    public bool BluetoothGranted => BluetoothPermission == PermissionStatus.Granted;
    public string BluetoothPermissionText => BluetoothGranted ? "Permis" : "Acces necesar";
    public string PhoneLocationAction => session.Preferences.PhoneLocationEnabled ? "Oprește" : "Activează";
    public string LocationPermissionText => LocationPermission == PermissionStatus.Granted ? "Permisă" : "Acces necesar";
    public string MapDistance => IsFresh && IsPhoneFresh && session.Position is { } sensor && PhonePosition is { } phone
        ? FormatDistance(GeoGeometry.DistanceMetres(sensor.Latitude, sensor.Longitude, phone.Latitude, phone.Longitude)) : "";
    public bool IsConnecting => session.Phase is ConnectionPhase.Scanning or ConnectionPhase.Connecting
        or ConnectionPhase.Synchronizing or ConnectionPhase.Reconnecting;
    public bool CanScan => !IsBusy && !IsConnecting;
    public bool CanConnect => !IsBusy;
    public bool CanSaveSettings => !IsBusy && !IsConnecting;
    public bool CanStart => IsConnected && !IsBusy && session.State?.Flags.HasFlag(StateFlags.GpsPowered) == false;
    public bool CanStop => IsConnected && !IsBusy && session.State?.Flags.HasFlag(StateFlags.GpsPowered) == true;
    public bool CanRestart => IsConnected && !IsBusy;
    public bool CanRetry => !IsBusy && !IsConnecting && !IsConnected && (session.Device is not null || session.Preferences.LastDeviceId is not null);
    public bool CanDisconnect => IsConnected || IsConnecting;
    public string SensorName => session.Device?.Name ?? session.Preferences.LastDeviceName ?? "Niciun senzor ales";
    public string RememberedDevice => session.Preferences.LastDeviceName ?? "Niciun dispozitiv memorat";
    public string Firmware => session.Info is { } info ? $"Firmware {info.Firmware} · protocol v{info.ProtocolVersion}" : "Firmware —";
    public string ConnectionText => session.Phase switch
    {
        ConnectionPhase.Scanning => "Încarc dispozitivele…",
        ConnectionPhase.Connecting => "Conectare…",
        ConnectionPhase.Synchronizing => "Sincronizare…",
        ConnectionPhase.Connected => "Bluetooth conectat",
        ConnectionPhase.Reconnecting => "Reconectare automată…",
        ConnectionPhase.BluetoothOff => "Bluetooth indisponibil",
        ConnectionPhase.PermissionRequired => "Permisiune necesară",
        ConnectionPhase.PairingRequired => "Împerechere necesară",
        ConnectionPhase.Error => "Conexiune eșuată",
        _ => "Bluetooth deconectat"
    };

    public string StatusTitle => !IsConnected ? ConnectionText : session.State?.State switch
    {
        GpsState.Booting => "Senzorul pornește",
        GpsState.Idle => "GPS în repaus",
        GpsState.Starting => "Pornire receptor GPS…",
        GpsState.Searching => "Caut sateliți…",
        GpsState.FixAcquired => IsFresh ? "Poziție recepționată" : "Aștept poziția actualizată…",
        GpsState.FixLost => "Semnal GPS pierdut",
        GpsState.SearchTimeout => "Căutarea durează prea mult",
        GpsState.Error => "Receptor GPS indisponibil",
        null => "Aștept starea senzorului…",
        _ => $"Stare GPS necunoscută ({(byte)session.State.State})"
    };

    public string StatusDetail
    {
        get
        {
            if (!IsConnected) return session.LastError ?? "";
            return session.State?.Error switch
            {
                GpsError.NotResponding => "GPS nu trimite date. Verifică alimentarea și cablul GPS TX → D2.",
                GpsError.BadData => "Date NMEA invalide. Verifică viteza UART: 9600 baud.",
                GpsError.FixTimeout => "Mută antena afară, cu cerul liber. Receptorul continuă căutarea.",
                GpsError.BleInitFailed => "Eroare Bluetooth raportată de firmware.",
                not null and not GpsError.None => $"Eroare GPS necunoscută ({(byte)session.State.Error}).",
                _ => session.State?.State switch
                {
                    GpsState.Searching or GpsState.Starting => $"Căutare: {session.State.SearchSeconds} s",
                    _ => ""
                }
            };
        }
    }

    public bool HasStatusDetail => !string.IsNullOrWhiteSpace(StatusDetail);
    public Color StatusColor => Color.FromArgb(session.State?.State is GpsState.Error or GpsState.SearchTimeout ? "#C2413A" : IsFresh ? "#2563EB" : "#64748B");
    public string Freshness => !HasPosition ? "FĂRĂ POZIȚIE" : IsFresh ? "FIX GPS ACTIV" : "ULTIMA POZIȚIE · DATE VECHI";
    public string Latitude => Coordinate(session.Position?.Latitude, "N", "S");
    public string Longitude => Coordinate(session.Position?.Longitude, "E", "V");
    public string Satellites => session.State?.Satellites.ToString(CultureInfo.InvariantCulture) ?? "—";
    public string Hdop => session.State?.Hdop?.ToString("0.00", CultureInfo.InvariantCulture) ?? "—";
    public string Accuracy => session.State?.Hdop switch { <= 1 => "Geometrie excelentă", <= 2 => "Geometrie bună", <= 5 => "Geometrie moderată", > 5 => "Geometrie slabă", _ => "Calitate necunoscută" };
    public string Altitude => session.Position is { } p && session.State?.Flags.HasFlag(StateFlags.AltitudeValid) == true
        ? p.AltitudeMetres.ToString("0.0", CultureInfo.InvariantCulture) : "—";
    public string Speed => session.Position?.SpeedKmh.ToString("0.0", CultureInfo.InvariantCulture) ?? "—";
    public string Course => session.Position?.CourseDegrees.ToString("0.0", CultureInfo.InvariantCulture) ?? "—";
    public string GpsTime => ValidTime?.ToString("HH:mm:ss", CultureInfo.InvariantCulture) ?? "—";
    public string GpsDate => ValidTime?.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) ?? "—";
    private DateTimeOffset? ValidTime => session.State?.Flags.HasFlag(StateFlags.TimeValid) == true ? session.Position?.UtcTime : null;
    public string Battery => session.State?.BatteryPercent is { } value ? $"{value}%" : "—";
    public string BatteryHint => session.State?.Flags.HasFlag(StateFlags.LowBattery) == true ? "Baterie descărcată" : "Senzor opțional";
    public string PositionAge => session.LastPositionAt is { } time
        ? $"Primită acum {(int)Math.Max(0, (DateTimeOffset.UtcNow - time).TotalSeconds)} s" : "Încă nu există un fix valid";
    public string SearchDuration => session.State is { } s ? $"Căutare: {s.SearchSeconds} s · funcționare: {TimeSpan.FromSeconds(s.UptimeSeconds):d\\z\\ hh\\:mm\\:ss}" : "Aștept telemetria senzorului";

    public async Task ActivateAsync()
    {
        try
        {
            await session.ResumeAsync();
            await RefreshPermissionsAsync();
            if (session.Preferences.PhoneLocationEnabled) await phoneLocation.StartAsync();
            if (!settingsLoaded)
            {
                AutoReconnect = session.Preferences.AutoReconnect;
                UpdateIntervalText = session.Preferences.UpdateIntervalMs.ToString(CultureInfo.InvariantCulture);
                SearchTimeoutText = session.Preferences.SearchTimeoutSeconds.ToString(CultureInfo.InvariantCulture);
                settingsLoaded = true;
            }
            Refresh();
        }
        catch (Exception ex) { Notice = ex.Message; }
    }

    public async Task DeactivateAsync()
    {
        ScanCommand.Cancel();
        try { await session.SuspendAsync(); await phoneLocation.StopAsync(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }

    [RelayCommand(CanExecute = nameof(CanScan))]
    private async Task ScanAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        Notice = "Încarc dispozitivele Bluetooth împerecheate…";
        Devices.Clear();
        try
        {
            foreach (var device in await session.ScanAsync(cancellationToken)) Devices.Add(device);
            Notice = Devices.Count == 0 ? "Niciun dispozitiv împerecheat" : "";
        }
        catch (OperationCanceledException) { Notice = "Căutare oprită."; }
        catch (Exception ex) { Notice = ex.Message; }
        finally { IsBusy = false; Refresh(); }
    }

    [RelayCommand(CanExecute = nameof(IsScanning))]
    private void CancelScan() => ScanCommand.Cancel();

    [RelayCommand]
    private void SelectDevice(SensorDevice device) => SelectedDevice = device;

    [RelayCommand(CanExecute = nameof(CanConnectSelected))]
    private Task ConnectSelectedAsync() => SelectedDevice is { } device ? ConnectAsync(device) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanConnect))]
    private async Task ConnectAsync(SensorDevice device)
    {
        if (device is null) return;
        await ExecuteAsync(async () =>
        {
            await session.ConnectAsync(device);
        });
    }

    [RelayCommand(CanExecute = nameof(CanRetry))]
    private Task RetryAsync() => ExecuteAsync(() => session.ResumeAsync(retry: true));

    [RelayCommand(CanExecute = nameof(CanDisconnect))]
    private Task DisconnectAsync()
    {
        ScanCommand.Cancel();
        return ExecuteAsync(() => session.SuspendAsync(manual: true));
    }

    [RelayCommand]
    private Task ChangeDeviceAsync() => ExecuteAsync(async () =>
    {
        await session.SuspendAsync(manual: true);
        SelectedDevice = null;
        Devices.Clear();
    });

    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task StartGpsAsync() => ExecuteAsync(() => session.ControlAsync(GpsCommand.Start));
    [RelayCommand(CanExecute = nameof(CanStop))]
    private Task StopGpsAsync() => ExecuteAsync(() => session.ControlAsync(GpsCommand.Stop));
    [RelayCommand(CanExecute = nameof(CanRestart))]
    private Task RestartGpsAsync() => ExecuteAsync(() => session.ControlAsync(GpsCommand.Restart));

    [RelayCommand]
    private Task ChooseDeviceAsync() => Shell.Current.GoToAsync("//main/devices/list");

    [RelayCommand]
    private Task GoSettingsAsync() => Shell.Current.GoToAsync("//main/settings/preferences");

    [RelayCommand]
    private Task CopyCoordinatesAsync() => ExecuteAsync(async () =>
    {
        if (session.Position is not { } p) return;
        await Clipboard.Default.SetTextAsync(FormattableString.Invariant($"{p.Latitude:F7}, {p.Longitude:F7}"));
        Notice = "Coordonate copiate";
    });

    [RelayCommand]
    private Task OpenMapAsync() => ExecuteAsync(async () =>
    {
        if (session.Position is not { } p) return;
        string url = FormattableString.Invariant($"https://www.openstreetmap.org/?mlat={p.Latitude}&mlon={p.Longitude}#map=17/{p.Latitude}/{p.Longitude}");
        if (!await Launcher.Default.OpenAsync(url)) Notice = "Nu pot deschide harta în browser.";
    });

    [RelayCommand(CanExecute = nameof(CanSaveSettings))]
    private Task SaveSettingsAsync() => ExecuteAsync(async () =>
    {
        if (!int.TryParse(UpdateIntervalText, NumberStyles.None, CultureInfo.InvariantCulture, out int interval) ||
            !int.TryParse(SearchTimeoutText, NumberStyles.None, CultureInfo.InvariantCulture, out int search))
            throw new ArgumentException("Introdu valori întregi pentru interval și timpul de căutare.");
        await session.SavePreferencesAsync(AutoReconnect, interval, search);
        Notice = "Setări salvate";
    });

    [RelayCommand]
    private static void OpenPermissions() => AppInfo.Current.ShowSettingsUI();

    public async Task RefreshPermissionsAsync()
    {
#if ANDROID
        BluetoothPermission = await Permissions.CheckStatusAsync<BluetoothPermissions>();
        LocationPermission = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
#else
        BluetoothPermission = PermissionStatus.Granted;
        if (session.Preferences.PhoneLocationEnabled)
            LocationPermission = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
#endif
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(CanEditPermissions))]
    private Task AllowBluetoothAsync() => ExecuteAsync(async () =>
    {
#if ANDROID
        BluetoothPermission = await Permissions.RequestAsync<BluetoothPermissions>();
#else
        BluetoothPermission = PermissionStatus.Granted;
#endif
        if (!BluetoothGranted) Notice = "Permisiune refuzată";
    });

    [RelayCommand(CanExecute = nameof(CanEditPermissions))]
    private Task TogglePhoneLocationAsync() => ExecuteAsync(async () =>
    {
        if (session.Preferences.PhoneLocationEnabled)
        {
            await phoneLocation.StopAsync(clear: true);
            await session.SetPhoneLocationEnabledAsync(false);
            return;
        }
        LocationPermission = await Permissions.RequestAsync<Permissions.LocationWhenInUse>();
        if (LocationPermission != PermissionStatus.Granted) { Notice = "Permisiune refuzată"; return; }
        await session.SetPhoneLocationEnabledAsync(true);
        await phoneLocation.StartAsync();
    });

    [RelayCommand]
    private Task PairDeviceAsync() => ExecuteAsync(async () =>
    {
        ScanCommand.Cancel();
        await session.SuspendAsync(manual: true);
#if ANDROID
        var intent = new Android.Content.Intent(Android.Provider.Settings.ActionBluetoothSettings);
        intent.AddFlags(Android.Content.ActivityFlags.NewTask);
        Android.App.Application.Context.StartActivity(intent);
#elif WINDOWS
        if (!await Launcher.Default.OpenAsync("ms-settings:bluetooth"))
            throw new IOException("Deschide manual setările Bluetooth ale sistemului.");
#endif
        Notice = "Revino și actualizează lista după împerechere";
    });

    private async Task ExecuteAsync(Func<Task> action)
    {
        IsBusy = true;
        Notice = "";
        try { await action(); }
        catch (Exception ex) { Notice = ex.Message; }
        finally { IsBusy = false; Refresh(); }
    }

    partial void OnIsBusyChanged(bool value) => Refresh();
    partial void OnSelectedDeviceChanged(SensorDevice? value) => Refresh();
    private void Refresh()
    {
        OnPropertyChanged(string.Empty);
        ScanCommand.NotifyCanExecuteChanged();
        CancelScanCommand.NotifyCanExecuteChanged();
        ConnectCommand.NotifyCanExecuteChanged();
        RetryCommand.NotifyCanExecuteChanged();
        DisconnectCommand.NotifyCanExecuteChanged();
        StartGpsCommand.NotifyCanExecuteChanged();
        StopGpsCommand.NotifyCanExecuteChanged();
        RestartGpsCommand.NotifyCanExecuteChanged();
        SaveSettingsCommand.NotifyCanExecuteChanged();
        ConnectSelectedCommand.NotifyCanExecuteChanged();
        AllowBluetoothCommand.NotifyCanExecuteChanged();
        TogglePhoneLocationCommand.NotifyCanExecuteChanged();
    }

    private static string FormatDistance(double metres) => metres < 1000 ? $"{metres:0} m" : $"{metres / 1000:0.0} km";

    private static string Coordinate(double? value, string positive, string negative) => value is { } v
        ? $"{Math.Abs(v).ToString("F7", CultureInfo.InvariantCulture)}° {(v < 0 ? negative : positive)}" : "—";
}
