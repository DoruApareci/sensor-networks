using SensorApp.Views;

namespace SensorApp;

public sealed class AppShell : Shell
{
    public AppShell(DashboardPage dashboard, DevicesPage devices, SettingsPage settings)
    {
        FlyoutBehavior = FlyoutBehavior.Disabled;
        Shell.SetTabBarBackgroundColor(this, Color.FromArgb("#102D2A"));
        Shell.SetTabBarForegroundColor(this, Color.FromArgb("#BDE676"));
        Shell.SetTabBarTitleColor(this, Color.FromArgb("#BDE676"));
        Shell.SetTabBarUnselectedColor(this, Color.FromArgb("#CBD8CE"));
        var tabs = new TabBar { Route = "main" };
        AddTab(tabs, "Date GPS", "dashboard", "live", dashboard);
        AddTab(tabs, "Dispozitive", "devices", "list", devices);
        AddTab(tabs, "Setări", "settings", "preferences", settings);
        Items.Add(tabs);
    }

    private static void AddTab(TabBar bar, string title, string route, string contentRoute, ContentPage page)
    {
        Shell.SetNavBarIsVisible(page, false);
        var tab = new Tab { Title = title, Route = route };
        tab.Items.Add(new ShellContent { Title = title, Route = contentRoute, Content = page });
        bar.Items.Add(tab);
    }
}
