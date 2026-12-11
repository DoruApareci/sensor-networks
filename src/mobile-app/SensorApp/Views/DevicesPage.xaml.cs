using SensorApp.ViewModels;

namespace SensorApp.Views;

public partial class DevicesPage : ContentPage
{
    private readonly SensorViewModel viewModel;
    public DevicesPage(SensorViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = this.viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        viewModel.Notice = "";
        await viewModel.ActivateAsync();
        if (viewModel.BluetoothGranted && viewModel.CanScan && !viewModel.IsConnected && viewModel.Devices.Count == 0)
            await viewModel.ScanCommand.ExecuteAsync(null);
    }
}
