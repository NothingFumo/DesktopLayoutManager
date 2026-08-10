using DesktopLayoutManager.App.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace DesktopLayoutManager.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Title = "DesktopLayoutManager - 桌面布局管理";
    }

    private void Nav_Loaded(object sender, RoutedEventArgs e)
    {
        Nav.SelectedItem = Nav.MenuItems[0];
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem item || item.Tag is not string tag)
        {
            return;
        }

        Type? page = tag switch
        {
            "Dashboard" => typeof(DashboardPage),
            "Snapshots" => typeof(SnapshotsPage),
            "Guard" => typeof(GuardPage),
            "Icons" => typeof(IconManagerPage),
            "HexEditor" => typeof(HexEditorPage),
            "Settings" => typeof(SettingsPage),
            _ => null
        };

        if (page != null)
        {
            ContentFrame.Navigate(page);
        }
    }
}
