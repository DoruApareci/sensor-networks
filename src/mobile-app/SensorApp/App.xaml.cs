using Microsoft.Extensions.DependencyInjection;
using SensorApp.ViewModels;

namespace SensorApp;

public partial class App : Application
{
    private readonly IServiceProvider services;
    private readonly SensorViewModel viewModel;

    public App(IServiceProvider services, SensorViewModel viewModel)
    {
        InitializeComponent();
        this.services = services;
        this.viewModel = viewModel;
        UserAppTheme = AppTheme.Light;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(services.GetRequiredService<AppShell>());
#if WINDOWS
        window.Title = "GPS Field · Rețele de senzori / USV";
        window.Width = 1080;
        window.Height = 900;
        window.MinimumWidth = 380;
        window.MinimumHeight = 600;
#endif
        window.Resumed += async (_, _) => await viewModel.ActivateAsync();
        window.Stopped += async (_, _) => await viewModel.DeactivateAsync();
        window.Destroying += async (_, _) => await viewModel.DeactivateAsync();
        return window;
    }
}
