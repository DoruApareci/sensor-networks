using SensorApp.Core.Protocol;

namespace SensorApp.Services;

public sealed class PhoneLocationService
{
    private CancellationTokenSource? cancellation;
    private Task? worker;
    private readonly SemaphoreSlim lifecycle = new(1, 1);
    private bool lastReadSucceeded;
    public event EventHandler? Changed;
    public DevicePosition? Position { get; private set; }
    public string Status { get; private set; } = "Dezactivată";
    public bool IsFresh => lastReadSucceeded && Position?.IsFresh(DateTimeOffset.UtcNow) == true;

    public async Task StartAsync()
    {
        await lifecycle.WaitAsync();
        try
        {
            if (worker is { IsCompleted: false }) return;
            cancellation?.Dispose();
            cancellation = new();
            worker = RunAsync(cancellation.Token);
        }
        finally { lifecycle.Release(); }
    }

    public async Task StopAsync(bool clear = false)
    {
        await lifecycle.WaitAsync();
        try
        {
            if (cancellation is not null) await cancellation.CancelAsync();
            if (worker is not null) await worker;
            worker = null;
            cancellation?.Dispose();
            cancellation = null;
            lastReadSucceeded = false;
            if (clear) { Position = null; Status = "Dezactivată"; }
            Changed?.Invoke(this, EventArgs.Empty);
        }
        finally { lifecycle.Release(); }
    }

    private async Task RunAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var permission = await MainThread.InvokeOnMainThreadAsync(Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>);
                    if (permission != PermissionStatus.Granted)
                    {
                        Position = null;
                        Status = "Permite locația în Setări";
                        lastReadSucceeded = false;
                        Changed?.Invoke(this, EventArgs.Empty);
                        break;
                    }
                    Status = "Localizare…";
                    Changed?.Invoke(this, EventArgs.Empty);
                    var request = new GeolocationRequest(GeolocationAccuracy.High, TimeSpan.FromSeconds(8));
                    var location = await MainThread.InvokeOnMainThreadAsync(() => Geolocation.Default.GetLocationAsync(request, token));
                    var position = location is null ? null : new DevicePosition(location.Latitude, location.Longitude, location.Accuracy, location.Timestamp);
                    if (position?.IsFresh(DateTimeOffset.UtcNow) == true)
                    {
                        Position = position;
                        lastReadSucceeded = true;
                        Status = position.AccuracyMetres is > 0 and < double.PositiveInfinity
                            ? $"Precizie ±{Math.Ceiling(position.AccuracyMetres.Value):0} m" : "Locație actualizată";
                    }
                    else { lastReadSucceeded = false; Status = "Locație indisponibilă"; }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
                catch (FeatureNotEnabledException) { lastReadSucceeded = false; Status = "Localizarea este oprită"; }
                catch (FeatureNotSupportedException) { lastReadSucceeded = false; Status = "Localizare indisponibilă"; break; }
                catch (PermissionException) { lastReadSucceeded = false; Position = null; Status = "Permite locația în Setări"; break; }
                catch (Exception ex) { lastReadSucceeded = false; Status = "Locație indisponibilă"; System.Diagnostics.Debug.WriteLine(ex); }
                Changed?.Invoke(this, EventArgs.Empty);
                await Task.Delay(TimeSpan.FromSeconds(10), token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { lastReadSucceeded = false; Changed?.Invoke(this, EventArgs.Empty); }
    }
}
