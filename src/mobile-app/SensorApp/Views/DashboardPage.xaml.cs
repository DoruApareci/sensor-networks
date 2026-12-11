using SensorApp.ViewModels;

namespace SensorApp.Views;

public partial class DashboardPage : ContentPage
{
    private readonly SensorViewModel viewModel;
    public DashboardPage(SensorViewModel viewModel)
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

    private async void OnRecenter(object? sender, EventArgs e) => await PositionMap.RecenterAsync();
}
