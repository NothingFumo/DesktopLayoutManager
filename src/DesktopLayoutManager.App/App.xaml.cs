using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using DesktopLayoutManager.Core.Guard;
using DesktopLayoutManager.Core.Interop;
using DesktopLayoutManager.Core.Services;
using Microsoft.Win32;

namespace DesktopLayoutManager.App;

public partial class App : System.Windows.Application
{
    private const int WmDisplayChange = 0x007E;
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "DesktopLayoutManager";

    private static readonly string AppData =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopLayoutManager");

    private static readonly string SnapshotsDir = Path.Combine(AppData, "snapshots");
    private static readonly string BackupsDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "desktop-layout-backups");

    private System.Windows.Forms.NotifyIcon? _trayIcon;
    private System.Windows.Forms.ToolStripMenuItem? _guardMenuItem;
    private System.Windows.Forms.ToolStripMenuItem? _autostartMenuItem;
    private HwndSource? _messageSource;
    private LayoutGuard? _guard;
    private MainWindow? _mainWindow;

    public static string DataDirectory => AppData;

    public static string BackupsDirectory => BackupsDir;

    public static string SnapshotsDirectory => SnapshotsDir;

    public static bool IsAutoStartEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunValueName) is string value &&
                   value.Contains("--tray", StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, true);
            if (value)
            {
                key.SetValue(RunValueName, $"\"{Environment.ProcessPath}\" --tray");
            }
            else
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 提权实例：执行缓存清理后退出
        if (e.Args.Contains("--clean-display-cache"))
        {
            var window = new MainWindow { Visibility = Visibility.Hidden };
            window.RunCleanDisplayCacheAndExit();
            return;
        }

        bool trayOnly = e.Args.Contains("--tray");

        _mainWindow = new MainWindow();
        if (!trayOnly)
        {
            _mainWindow.Show();
        }

        CreateTrayIcon();
        if (trayOnly)
        {
            _trayIcon!.ShowBalloonTip(3000, "DesktopLayoutManager",
                "守护已运行于托盘，将自动恢复显示模式切换后的图标布局。",
                System.Windows.Forms.ToolTipIcon.Info);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _guard?.Dispose();
        _guard = null;
        _messageSource?.Dispose();
        _trayIcon?.Dispose();
        base.OnExit(e);
    }

    /// <summary>创建托盘图标与菜单。</summary>
    private void CreateTrayIcon()
    {
        _trayIcon = new System.Windows.Forms.NotifyIcon
        {
            Text = "DesktopLayoutManager",
            Icon = System.Drawing.SystemIcons.Application,
            Visible = true,
            ContextMenuStrip = new System.Windows.Forms.ContextMenuStrip()
        };

        _trayIcon.ContextMenuStrip.Items.Add("打开主界面", null, (_, _) => ShowMainWindow());
        _guardMenuItem = new System.Windows.Forms.ToolStripMenuItem("自动守护", null, (_, _) =>
            ToggleGuard((bool)_guardMenuItem!.Checked!));
        _guardMenuItem.Checked = true;
        _trayIcon.ContextMenuStrip.Items.Add(_guardMenuItem);
        _autostartMenuItem = new System.Windows.Forms.ToolStripMenuItem("开机自启", null, (_, _) =>
            IsAutoStartEnabled = !IsAutoStartEnabled)
        {
            Checked = IsAutoStartEnabled
        };
        _trayIcon.ContextMenuStrip.Items.Add(_autostartMenuItem);
        _trayIcon.ContextMenuStrip.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        _trayIcon.ContextMenuStrip.Items.Add("退出", null, (_, _) => Shutdown());
        _trayIcon.DoubleClick += (_, _) => ShowMainWindow();

        StartGuard();
    }

    private void ShowMainWindow()
    {
        if (_mainWindow == null)
        {
            _mainWindow = new MainWindow();
        }

        _mainWindow.Show();
        _mainWindow.Activate();
    }

    /// <summary>启动守护 + WM_DISPLAYCHANGE 挂钩（消息窗口）。</summary>
    private void StartGuard()
    {
        if (_guard != null)
        {
            return;
        }

        var listView = new DesktopListView();
        var store = new SnapshotStore(SnapshotsDir);
        var restore = new LayoutRestoreService(listView);
        var s = Settings.Load();
        _guard = new LayoutGuard(listView, store, restore, new GuardOptions
        {
            StabilitySamples = s.StabilitySamples,
            StabilityTimeoutSeconds = s.StabilityTimeoutSeconds,
            MinMatchRatio = s.MinMatchRatio,
            MaxCountDeviation = s.MaxCountDeviation
        });
        _guard.Notified += n => Dispatcher.Invoke(() =>
        {
            _trayIcon?.ShowBalloonTip(3000, "DesktopLayoutManager 守护",
                n.Message, n.IsError ? System.Windows.Forms.ToolTipIcon.Warning : System.Windows.Forms.ToolTipIcon.Info);
            _mainWindow?.OnGuardNotification(n.Message);
        });
        _guard.Start();

        // 消息窗口接收 WM_DISPLAYCHANGE
        var parameters = new HwndSourceParameters("DesktopLayoutManagerMessageWindow")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _messageSource = new HwndSource(parameters);
        _messageSource.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (msg == WmDisplayChange)
            {
                _guard.SignalTopologyChanged();
            }

            return IntPtr.Zero;
        });
    }

    private void ToggleGuard(bool enable)
    {
        if (_guard == null)
        {
            return;
        }

        if (enable)
        {
            _guard.Start();
        }
        else
        {
            _guard.Stop();
        }
    }
}
