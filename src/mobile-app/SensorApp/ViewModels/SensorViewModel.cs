using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SensorApp.Core.Protocol;
using SensorApp.Core.Services;

namespace SensorApp.ViewModels;

public partial class SensorViewModel : ObservableObject
{
    private readonly SensorSession session;
    private bool settingsLoaded;
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string Notice { get; set; } = "";
    [ObservableProperty] public partial bool AutoReconnect { get; set; } = true;
    [ObservableProperty] public partial string UpdateIntervalText { get; set; } = "1000";
    [ObservableProperty] public partial string SearchTimeoutText { get; set; } = "300";

    public SensorViewModel(SensorSession session)
    {
        this.session = session;
        session.Changed += (_, _) => MainThread.BeginInvokeOnMainThread(Refresh);
    }

    public ObservableCollection<SensorDevice> Devices { get; } = [];
    public bool IsConnected => session.IsConnected;
    public bool IsFresh => session.HasFreshPosition;
    public bool HasPosition => session.Position is not null;
    public bool IsScanning => session.Phase == ConnectionPhase.Scanning;
    public GpsPosition? MapPosition => session.Position;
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
            if (!IsConnected) return session.LastError ?? (IsConnecting
                ? "Verific alimentarea, conexiunea și protocolul senzorului."
                : "Alege senzorul din fila Dispozitive. Următoarele conexiuni se fac automat.");
            return session.State?.Error switch
            {
                GpsError.NotResponding => "GPS nu trimite date. Verifică alimentarea și cablul GPS TX → D2.",
                GpsError.BadData => "Date NMEA invalide. Verifică viteza UART: 9600 baud.",
                GpsError.FixTimeout => "Mută antena afară, cu cerul liber. Receptorul continuă căutarea.",
                GpsError.BleInitFailed => "Eroare Bluetooth raportată de firmware.",
                not null and not GpsError.None => $"Eroare GPS necunoscută ({(byte)session.State.Error}).",
                _ => session.State?.State switch
                {
                    GpsState.Idle => "Apasă Pornește pentru a relua căutarea sateliților.",
                    GpsState.Searching or GpsState.Starting => $"Antena are nevoie de cer liber · căutare de {session.State.SearchSeconds} s.",
                    GpsState.FixLost => "Caut din nou semnal. Ultima poziție rămâne vizibilă pe hartă.",
                    GpsState.FixAcquired when IsFresh => "Date de la receptorul Arduino · timp GPS în UTC.",
                    _ => "Aștept date GPS valide de la senzor."
                }
            };
        }
    }

    public Color StatusColor => Color.FromArgb(IsFresh ? "#BDE676" : IsConnected ? "#FFD280" : "#D6E4E0");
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
    public string Battery => session.State?.BatteryPercent is { } value ? $"{value}%" : "Neconectată";
    public string BatteryHint => session.State?.Flags.HasFlag(StateFlags.LowBattery) == true ? "Baterie descărcată" : "Senzor opțional";
    public string PositionAge => session.LastPositionAt is { } time
        ? $"Primită acum {(int)Math.Max(0, (DateTimeOffset.UtcNow - time).TotalSeconds)} s" : "Încă nu există un fix valid";
    public string SearchDuration => session.State is { } s ? $"Căutare: {s.SearchSeconds} s · funcționare: {TimeSpan.FromSeconds(s.UptimeSeconds):d\\z\\ hh\\:mm\\:ss}" : "Aștept telemetria senzorului";

    public async Task ActivateAsync()
    {
        try
        {
            await session.ResumeAsync();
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
        try { await session.SuspendAsync(); }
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
            Notice = Devices.Count == 0 ? "Niciun dispozitiv împerecheat. Împerechează HC-05 în setările Bluetooth, apoi actualizează lista."
                : "Alege modulul HC-05 din listă. Celelalte dispozitive Bluetooth nu sunt neapărat senzori GPS.";
        }
        catch (OperationCanceledException) { Notice = "Căutare oprită."; }
        catch (Exception ex) { Notice = ex.Message; }
        finally { IsBusy = false; Refresh(); }
    }

    [RelayCommand(CanExecute = nameof(IsScanning))]
    private void CancelScan() => ScanCommand.Cancel();

    [RelayCommand(CanExecute = nameof(CanConnect))]
    private async Task ConnectAsync(SensorDevice device)
    {
        if (device is null) return;
        await ExecuteAsync(async () =>
        {
            await session.ConnectAsync(device);
            await Shell.Current.GoToAsync("//main/dashboard/live");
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

    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task StartGpsAsync() => ExecuteAsync(() => session.ControlAsync(GpsCommand.Start));
    [RelayCommand(CanExecute = nameof(CanStop))]
    private Task StopGpsAsync() => ExecuteAsync(() => session.ControlAsync(GpsCommand.Stop));
    [RelayCommand(CanExecute = nameof(CanRestart))]
    private Task RestartGpsAsync() => ExecuteAsync(() => session.ControlAsync(GpsCommand.Restart));

    [RelayCommand]
    private Task ChooseDeviceAsync() => Shell.Current.GoToAsync("//main/devices/list");

    [RelayCommand]
    private Task CopyCoordinatesAsync() => ExecuteAsync(async () =>
    {
        if (session.Position is not { } p) return;
        await Clipboard.Default.SetTextAsync(FormattableString.Invariant($"{p.Latitude:F7}, {p.Longitude:F7}"));
        Notice = "Coordonate copiate. Verifică indicatorul de prospețime înainte de utilizare.";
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
        Notice = IsConnected ? "Setări salvate în SQLite și aplicate senzorului." : "Setări salvate. Vor fi aplicate la următoarea conectare.";
    });

    [RelayCommand]
    private static void OpenPermissions() => AppInfo.Current.ShowSettingsUI();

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
        Notice = "Împerechează HC-05 (PIN uzual 1234 sau 0000), apoi revino și actualizează lista.";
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
    }

    private static string Coordinate(double? value, string positive, string negative) => value is { } v
        ? $"{Math.Abs(v).ToString("F7", CultureInfo.InvariantCulture)}° {(v < 0 ? negative : positive)}" : "—";
}
