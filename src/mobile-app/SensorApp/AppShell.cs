using SensorApp.Views;

namespace SensorApp;

public sealed class AppShell : Shell
{
    public AppShell(DashboardPage dashboard, DevicesPage devices, SettingsPage settings)
    {
        FlyoutBehavior = FlyoutBehavior.Disabled;
        Shell.SetBackgroundColor(this, Colors.White);
        Shell.SetForegroundColor(this, Color.FromArgb("#111827"));
        Shell.SetTabBarBackgroundColor(this, Colors.White);
        Shell.SetTabBarForegroundColor(this, Color.FromArgb("#2563EB"));
        Shell.SetTabBarTitleColor(this, Color.FromArgb("#2563EB"));
        Shell.SetTabBarUnselectedColor(this, Color.FromArgb("#64748B"));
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
