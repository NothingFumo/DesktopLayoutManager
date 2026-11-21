using System.Windows;
using System.Windows.Controls;
using DesktopLayoutManager.App.Wpf.Views;

namespace DesktopLayoutManager.App.Wpf;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Current = this;
        Nav.SelectedIndex = 0;
        LoadWindowIcon();
    }

    /// <summary>当前主窗口（供页面内跳转发起导航）。</summary>
    public static MainWindow? Current { get; private set; }

    /// <summary>按 Tag 切换导航项。</summary>
    public void NavigateTo(string tag)
    {
        foreach (var item in Nav.Items.OfType<ListBoxItem>())
        {
            if (item.Tag as string == tag)
            {
                Nav.SelectedItem = item;
                return;
            }
        }
    }

    /// <summary>窗口图标：从输出目录 Assets/app.ico 加载（WPF Icon 资源路径在 None 构建下无效）。</summary>
    private void LoadWindowIcon()
    {
        try
        {
            string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
            if (!File.Exists(iconPath))
            {
                return;
            }

            using var icon = new System.Drawing.Icon(iconPath, 32, 32);
            Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle,
                System.Windows.Int32Rect.Empty,
                System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        }
        catch
        {
            // 图标加载失败不影响功能
        }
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
