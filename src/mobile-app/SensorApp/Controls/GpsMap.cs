using SensorApp.Core.Protocol;

namespace SensorApp.Controls;

public sealed class GpsMap : ContentView
{
    public static readonly BindableProperty PositionProperty = BindableProperty.Create(nameof(Position), typeof(GpsPosition),
        typeof(GpsMap), null, propertyChanged: OnPositionChanged);
    public static readonly BindableProperty IsFreshProperty = BindableProperty.Create(nameof(IsFresh), typeof(bool),
        typeof(GpsMap), false, propertyChanged: OnPositionChanged);
    private readonly WebView web = new() { HeightRequest = 330,
        UserAgent = "GPSField/0.2.0 (+https://github.com/DoruApareci/sensor-networks)" };
    private readonly Label error = new() { Text = "Harta se încarcă…", Margin = 16, TextColor = Color.FromArgb("#6B7772") };
    private bool loaded, ready;

    public GpsMap()
    {
        var grid = new Grid();
        grid.Children.Add(web);
        grid.Children.Add(error);
        error.InputTransparent = true;
        Content = grid;
        Loaded += LoadMap;
        web.Navigated += async (_, e) =>
        {
            ready = e.Result == WebNavigationResult.Success;
            error.IsVisible = !ready;
            if (!ready) error.Text = "La încărcarea hărții a apărut o eroare. Poți deschide poziția în browser.";
            await UpdateAsync();
        };
        web.Navigating += (_, e) =>
        {
            if (!Uri.TryCreate(e.Url, UriKind.Absolute, out var link) || link.Scheme is not ("http" or "https")) return;
            e.Cancel = true;
            // Only attribution links leave the map; local document navigation must not launch a browser.
            if (link.Host is not ("www.openstreetmap.org" or "leafletjs.com")) return;
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try { await Launcher.Default.OpenAsync(e.Url); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            });
        };
    }

    public GpsPosition? Position { get => (GpsPosition?)GetValue(PositionProperty); set => SetValue(PositionProperty, value); }
    public bool IsFresh { get => (bool)GetValue(IsFreshProperty); set => SetValue(IsFreshProperty, value); }

    private async void LoadMap(object? sender, EventArgs e)
    {
        if (loaded) { await UpdateAsync(); return; }
        loaded = true;
        try
        {
            static async Task<string> Read(string name)
            {
                using var stream = await FileSystem.Current.OpenAppPackageFileAsync(name);
                using var reader = new StreamReader(stream);
                return await reader.ReadToEndAsync();
            }
            string html = (await Read("map.html"))
                .Replace("/*LEAFLET_CSS*/", await Read("leaflet.css"))
                .Replace("/*LEAFLET_JS*/", await Read("leaflet.js"));
            web.Source = new HtmlWebViewSource { Html = html };
        }
        catch (Exception ex) { error.Text = $"Harta nu poate fi încărcată: {ex.Message}"; }
    }

    private static void OnPositionChanged(BindableObject bindable, object oldValue, object newValue) =>
        MainThread.BeginInvokeOnMainThread(async () => await ((GpsMap)bindable).UpdateAsync());

    private async Task UpdateAsync()
    {
        if (!ready) return;
        try
        {
            string json = Position is { } p
                ? FormattableString.Invariant($"{{\"latitude\":{p.Latitude:R},\"longitude\":{p.Longitude:R}}}") : "null";
            await web.EvaluateJavaScriptAsync($"window.updateGps && window.updateGps({json},{(IsFresh ? "true" : "false")});");
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }

    public async Task RecenterAsync()
    {
        if (!ready) return;
        try { await web.EvaluateJavaScriptAsync("window.recenterGps && window.recenterGps();"); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }
}
