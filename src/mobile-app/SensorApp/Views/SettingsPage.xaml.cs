using SensorApp.ViewModels;

namespace SensorApp.Views;

public partial class SettingsPage : ContentPage
{
    private readonly SensorViewModel viewModel;
    public SettingsPage(SensorViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = this.viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        viewModel.Notice = "";
        await viewModel.ActivateAsync();
    }
}
