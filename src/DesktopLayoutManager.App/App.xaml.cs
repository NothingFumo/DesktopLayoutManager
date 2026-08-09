using System.Runtime.InteropServices;
using DesktopLayoutManager.App.Interop;
using System.Text;
using DesktopLayoutManager.App.Pages;
using DesktopLayoutManager.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DesktopLayoutManager.App;

public partial class App : Application
{
    private const int WmDisplayChange = 0x007E;
    private const int GwlWndProc = -4;

    private Window? _window;
    private NativeTrayIcon? _tray;
    private IntPtr _windowHandle;
    private WndProcDelegate? _wndProcDelegate;
    private IntPtr _originalWndProc;
    private bool _trayOnly;
    private bool _cleanDisplayCache;
    private Mutex? _singleInstanceMutex;

    /// <summary>主窗口根元素（主题切换用）。</summary>
    public static FrameworkElement? RootElement { get; private set; }

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWindowLongPtrW(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    private static extern IntPtr CallWindowProcW(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    private const uint SwpHideWindow = 0x0080;
    private const int SwHide = 0;

    public App()
    {
        InitializeComponent();
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            AppServices.Guard?.Dispose();
            _tray?.Dispose();
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var cmd = Environment.GetCommandLineArgs();
        _trayOnly = cmd.Contains("--tray");
        _cleanDisplayCache = cmd.Contains("--clean-display-cache");

        // 单实例（守护 + 托盘要求）
        _singleInstanceMutex = new Mutex(true, "DesktopLayoutManager.SingleInstance", out bool isNew);
        if (!isNew)
        {
            Exit();
            return;
        }

        _window = new MainWindow();
        _window.Activate();
        RootElement = _window.Content as FrameworkElement;
        _windowHandle = WinRT.Interop.WindowNative.GetWindowHandle(_window);

        // 托盘 + 守护
        _tray = new NativeTrayIcon();
        _tray.MenuClicked += OnTrayMenuClicked;
        _tray.SetTooltip("DesktopLayoutManager");
        BuildTrayMenu();

        var guard = AppServices.CreateGuard();
        guard.Notified += OnGuardNotified;
        if (AppServices.Settings.GuardEnabled)
        {
            guard.Start();
        }

        // WM_DISPLAYCHANGE 挂钩（子类化主窗口）
        _wndProcDelegate = WndProcHook;
        _originalWndProc = SetWindowLongPtrW(_windowHandle, GwlWndProc,
            Marshal.GetFunctionPointerForDelegate(_wndProcDelegate));

        if (_trayOnly)
        {
            // 托盘模式：隐藏窗口
            ShowWindow(_windowHandle, SwHide);
            SetWindowPos(_windowHandle, IntPtr.Zero, 0, 0, 0, 0, SwpHideWindow);
        }

        if (_cleanDisplayCache)
        {
            _window.Close();
            RunCleanDisplayCache();
            return;
        }

        // 首启引导
        if (!AppServices.Settings.FirstRunDone && AppServices.SnapshotStore.List().Count == 0)
        {
            _ = ShowFirstRunWizardAsync();
        }
    }

    private IntPtr WndProcHook(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WmDisplayChange)
        {
            AppServices.Guard?.SignalTopologyChanged();
        }

        return CallWindowProcW(_originalWndProc, hWnd, msg, wParam, lParam);
    }

    private void OnGuardNotified(Core.Guard.GuardNotification notification)
    {
        AppServices.History.Append(notification.Message,
            notification.IsError ? GuardEventLevel.Error : GuardEventLevel.Info);
        if (_tray != null)
        {
            try
            {
                _tray.ShowBalloon("DesktopLayoutManager 守护", notification.Message, notification.IsError);
            }
            catch
            {
                // 托盘通知失败不影响功能
            }
        }
    }

    private void BuildTrayMenu()
    {
        if (_tray == null)
        {
            return;
        }

        List<MenuItem> items = BuildTrayItems();
        _tray.MenuProvider = () => BuildTrayItems();
    }

    private List<MenuItem> BuildTrayItems()
    {
        var items = new List<MenuItem>
        {
            new() { Text = "打开主界面" },
            new() { IsSeparator = true },
            new() { Text = "采集并保存布局" },
            new() { Text = "立即恢复上次布局" },
            new() { Text = "撤销上次恢复", IsChecked = AppServices.Undo.Exists },
            new() { Text = "切换显示模式", Children =
            {
                new() { Text = "扩展 extend" },
                new() { Text = "仅电脑屏幕 internal" },
                new() { Text = "复制 clone" },
                new() { Text = "仅第二屏幕 external" }
            }},
            new() { IsSeparator = true },
            new() { Text = "自动守护", IsChecked = AppServices.Guard?.IsRunning == true },
            new() { Text = "开机自启", IsChecked = AppServices.IsAutoStartEnabled },
            new() { IsSeparator = true },
            new() { Text = "退出" }
        };
        return items;
    }

    private void OnTrayMenuClicked(int id, bool? isChecked)
    {
        switch (id)
        {
            case 1: // 打开主界面
                ShowMainWindow();
                break;
            case 3: // 采集并保存
                try
                {
                    var snapshot = AppServices.Capture.Capture($"布局 {DateTime.Now:yyyy-MM-dd HH:mm}");
                    AppServices.SnapshotStore.Save(snapshot);
                    _tray?.ShowBalloon("采集完成", $"{snapshot.Layout.Icons.Count} 个图标已保存。");
                }
                catch (Exception ex)
                {
                    _tray?.ShowBalloon("采集失败", ex.Message, true);
                }

                break;
            case 4: // 立即恢复上次布局
                RestoreLatestFromTray();
                break;
            case 5: // 撤销上次恢复
                UndoFromTray();
                break;
            case 7: // 扩展
            case 8:
            case 9:
            case 10:
                SwitchModeFromTray(id - 6);
                break;
            case 12: // 自动守护
                if (AppServices.Guard == null)
                {
                    break;
                }

                if (AppServices.Guard.IsRunning)
                {
                    AppServices.Guard.Stop();
                }
                else
                {
                    AppServices.Guard.Start();
                }

                BuildTrayMenu();
                break;
            case 13: // 开机自启
                AppServices.IsAutoStartEnabled = !AppServices.IsAutoStartEnabled;
                BuildTrayMenu();
                break;
            case 15: // 退出
                Exit();
                break;
        }
    }

    private void RestoreLatestFromTray()
    {
        try
        {
            var latest = AppServices.SnapshotStore.List().FirstOrDefault();
            if (latest == null)
            {
                _tray?.ShowBalloon("无可恢复布局", "请先采集保存布局。", true);
                return;
            }

            AppServices.Undo.Save(AppServices.Capture.Capture("撤销快照"));
            var result = AppServices.Restore.Restore(latest.Layout);
            _tray?.ShowBalloon("已恢复", $"「{latest.Name}」{result.RestoredCount}/{result.CurrentIconCount} 个图标。");
        }
        catch (Exception ex)
        {
            _tray?.ShowBalloon("恢复失败", ex.Message, true);
        }
    }

    private void UndoFromTray()
    {
        try
        {
            var undo = AppServices.Undo.Load();
            if (undo == null)
            {
                _tray?.ShowBalloon("无撤销快照", "没有可撤销的恢复操作。");
                return;
            }

            var result = AppServices.Restore.Restore(undo.Layout);
            AppServices.Undo.Clear();
            _tray?.ShowBalloon("已撤销", $"已恢复 {result.RestoredCount} 个图标。");
        }
        catch (Exception ex)
        {
            _tray?.ShowBalloon("撤销失败", ex.Message, true);
        }
    }

    private void SwitchModeFromTray(int mode)
    {
        try
        {
            var switcher = new Core.Display.DisplaySwitcher();
            switcher.Switch((Core.Model.DisplayMode)mode, 8);
            var topology = Core.Services.LayoutCaptureService.BuildTopology(Core.Services.ScreenProbe.ReadScreens());
            var icons = AppServices.ListView.ReadIcons();
            var grid = Core.Services.LayoutCaptureService.InferGrid(icons);
            var matched = AppServices.SnapshotStore.FindBestMatch(grid, topology, (Core.Model.DisplayMode)mode);
            if (matched != null)
            {
                var result = AppServices.Restore.Restore(matched.Layout);
                _tray?.ShowBalloon("切换完成", $"已恢复「{matched.Name}」：{result.RestoredCount}/{result.CurrentIconCount} 个图标。");
            }
            else
            {
                _tray?.ShowBalloon("切换完成", "当前拓扑/网格无匹配快照，未自动恢复。");
            }
        }
        catch (Exception ex)
        {
            _tray?.ShowBalloon("切换失败", ex.Message, true);
        }
    }

    private void ShowMainWindow()
    {
        if (_window == null)
        {
            return;
        }

        ShowWindow(_windowHandle, 5); // SW_SHOW
        _window.Activate();
    }

    private async Task ShowFirstRunWizardAsync()
    {
        if (_window?.Content is not FrameworkElement root)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = root.XamlRoot,
            Title = "欢迎使用 DesktopLayoutManager",
            CloseButtonText = "跳过",
            PrimaryButtonText = "下一步",
            DefaultButton = ContentDialogButton.Primary
        };
        var panel = new StackPanel { Spacing = 8 };
        var stepText = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var skipCheck = new CheckBox { Content = "不再显示引导", IsChecked = false };
        panel.Children.Add(stepText);
        panel.Children.Add(skipCheck);

        int step = 0;
        string[] steps =
        [
            "本工具守护您的桌面图标布局：Win+P 切换显示模式后，自动把图标恢复到原来的位置。\n\n点击「下一步」采集当前布局作为第一个快照。",
            "正在采集当前桌面布局…",
            "守护已启动。您可以随时通过托盘图标操作，或在主界面调整设置。"
        ];
        stepText.Text = steps[0];

        var tcs = new TaskCompletionSource<bool>();
        dialog.PrimaryButtonClick += async (s, e) =>
        {
            if (step == 0)
            {
                e.Cancel = true;
                step = 1;
                stepText.Text = steps[1];
                try
                {
                    var snapshot = AppServices.Capture.Capture($"布局 {DateTime.Now:yyyy-MM-dd HH:mm}");
                    AppServices.SnapshotStore.Save(snapshot);
                    step = 2;
                    stepText.Text = steps[2];
                    dialog.PrimaryButtonText = "完成";
                    skipCheck.Visibility = Visibility.Visible;
                }
                catch (Exception ex)
                {
                    stepText.Text = $"采集失败：{ex.Message}\n点击「下一步」重试。";
                    step = 0;
                    dialog.PrimaryButtonText = "重试";
                }
            }
            else if (step == 2)
            {
                if (skipCheck.IsChecked == true)
                {
                    AppServices.Settings.FirstRunDone = true;
                    AppServices.Settings.Save();
                }

                dialog.Hide();
                tcs.TrySetResult(true);
            }
        };

        dialog.Closed += (_, _) => tcs.TrySetResult(false);
        _ = dialog.ShowAsync();
        await tcs.Task;
    }

    private void RunCleanDisplayCache()
    {
        try
        {
            var cleaner = new Core.Display.DisplayCacheCleaner
            {
                ActivePatterns = Core.Display.DisplayCacheCleaner.DetectActivePatterns().ToArray()
            };
            var preview = cleaner.DryRun();
            string backupDir = AppServices.Backup.CreateBackup();
            var deleted = cleaner.Clean();
            MessageBoxW(IntPtr.Zero,
                $"已删除 {deleted.Count}/{preview.Count} 个缓存条目。\n备份目录：{backupDir}",
                "清理完成", 0x00000040);
        }
        catch (Exception ex)
        {
            MessageBoxW(IntPtr.Zero, ex.Message, "清理失败", 0x00000010);
        }

        Exit();
    }
}
