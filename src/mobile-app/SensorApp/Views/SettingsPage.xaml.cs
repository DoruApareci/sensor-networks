using SensorApp.ViewModels;

namespace SensorApp.Views;

public partial class SettingsPage : ContentPage
{
    public SettingsPage(SensorViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
