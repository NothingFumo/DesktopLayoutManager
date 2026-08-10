using System.Windows;
using System.Windows.Controls;
using DesktopLayoutManager.App.Wpf.Views;

namespace DesktopLayoutManager.App.Wpf;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Nav.SelectedIndex = 0;
    }

    private void Nav_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Nav.SelectedItem is not ListBoxItem item || item.Tag is not string tag)
        {
            return;
        }

        PageHost.Content = tag switch
        {
            "Dashboard" => new DashboardView(),
            "Snapshots" => new SnapshotsView(),
            "Guard" => new GuardView(),
            "HexEditor" => new HexEditorView(),
            "Icons" => new IconsView(),
            "Settings" => new SettingsView(),
            _ => null
        };
    }
}
