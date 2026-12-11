using Microsoft.Extensions.Logging;
using SensorApp.Core.Services;
using SensorApp.Services;
using SensorApp.ViewModels;
using SensorApp.Views;

namespace SensorApp;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
#if WINDOWS
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Path.Combine(FileSystem.Current.AppDataDirectory, "WebView2"));
#endif
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>().ConfigureFonts(fonts =>
        {
            fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
            fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
        });
        builder.Services.AddSingleton<ISettingsStore>(_ => new SettingsStore(Path.Combine(FileSystem.Current.AppDataDirectory, "gps-field.db3")));
        builder.Services.AddSingleton<ISensorTransport, SppSensorTransport>();
        builder.Services.AddSingleton<SensorSession>();
        builder.Services.AddSingleton<PhoneLocationService>();
        builder.Services.AddSingleton<SensorViewModel>();
        builder.Services.AddSingleton<DashboardPage>();
        builder.Services.AddSingleton<DevicesPage>();
        builder.Services.AddSingleton<SettingsPage>();
        builder.Services.AddSingleton<AppShell>();
#if DEBUG
        builder.Logging.AddDebug();
#endif
        return builder.Build();
    }
}
