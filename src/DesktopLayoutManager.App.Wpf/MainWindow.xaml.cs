using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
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

    private bool _darkTitleBar;

    /// <summary>Win10 标题栏明暗跟随（DWMWA_USE_IMMERSIVE_DARK_MODE = 20，19041+ 可用）。</summary>
    public void ApplyTitleBarTheme(bool dark)
    {
        _darkTitleBar = dark;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            ApplyTitleBarTheme(hwnd, dark);
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyTitleBarTheme(new WindowInteropHelper(this).Handle, _darkTitleBar);
    }

    private static void ApplyTitleBarTheme(IntPtr hwnd, bool dark)
    {
        try
        {
            var value = dark ? 1 : 0;
            _ = DwmSetWindowAttribute(hwnd, 20, ref value, sizeof(int));
        }
        catch
        {
            // 旧系统不支持时忽略，标题栏保持系统默认
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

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
