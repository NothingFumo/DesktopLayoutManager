using DesktopLayoutManager.App.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DesktopLayoutManager.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Title = "DesktopLayoutManager - 桌面布局管理";
        Current = this;
    }

    /// <summary>当前主窗口（供页面内跳转发起导航）。</summary>
    public static MainWindow? Current { get; private set; }

    /// <summary>按 Tag 切换导航项（概览 → 守护页「查看全部」等入口使用）。</summary>
    public void NavigateTo(string tag)
    {
        foreach (var item in Nav.MenuItems.OfType<NavigationViewItem>())
            if (item.Tag as string == tag)
            {
                Nav.SelectedItem = item;
                return;
            }
    }

    private void Nav_Loaded(object sender, RoutedEventArgs e)
    {
        Nav.SelectedItem = Nav.MenuItems[0];
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem item || item.Tag is not string tag) return;

        var page = tag switch
        {
            "Dashboard" => typeof(DashboardPage),
            "Snapshots" => typeof(SnapshotsPage),
            "Guard" => typeof(GuardPage),
            "Icons" => typeof(IconManagerPage),
            "HexEditor" => typeof(HexEditorPage),
            "Settings" => typeof(SettingsPage),
            _ => null
        };

        if (page != null) ContentFrame.Navigate(page);
    }
}