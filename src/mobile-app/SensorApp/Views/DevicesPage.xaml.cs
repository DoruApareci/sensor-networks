using SensorApp.ViewModels;

namespace SensorApp.Views;

public partial class DevicesPage : ContentPage
{
    public DevicesPage(SensorViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
