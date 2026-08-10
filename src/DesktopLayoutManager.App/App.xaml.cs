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

        // CLI 命令模式：跳过单实例（与 GUI 无共享写状态），执行后退出，不初始化 UI
        if (TryRunCli(cmd))
        {
            Exit();
            return;
        }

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

        // 窗口图标（标题栏/任务栏）：优先 Assets/app.ico，回退自身 exe
        try
        {
            string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
            _window.AppWindow.SetIcon(File.Exists(iconPath) ? iconPath : Environment.ProcessPath);
        }
        catch
        {
            // 图标设置失败不影响功能
        }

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

    /// <summary>
    /// 命令行命令模式（借鉴 DesktopIconLayout 的 --capture/--restore）：
    /// --capture &lt;json&gt; 采集当前布局到文件；--restore &lt;json&gt; 恢复文件中的布局并输出结果。
    /// 跳过单实例检查：capture 只读、restore 写桌面位置（不改变拓扑，守护不触发），与 GUI 并行安全。
    /// </summary>
    private static bool TryRunCli(string[] args)
    {
        int i = Array.IndexOf(args, "--capture");
        if (i >= 0 && i + 1 < args.Length)
        {
            var snapshot = AppServices.Capture.Capture($"CLI {DateTime.Now:yyyy-MM-dd HH:mm}");
            SnapshotStore.SaveToFile(args[i + 1], snapshot);
            Console.WriteLine($"已采集 {snapshot.Layout.Icons.Count} 个图标 → {args[i + 1]}");
            return true;
        }

        i = Array.IndexOf(args, "--restore");
        if (i >= 0 && i + 1 < args.Length)
        {
            var snapshot = SnapshotStore.LoadFromFile(args[i + 1]);
            if (snapshot == null)
            {
                Console.Error.WriteLine($"布局文件无效：{args[i + 1]}");
                return true;
            }

            AppServices.Undo.Save(AppServices.Capture.Capture("撤销快照"));
            var result = AppServices.Restore.Restore(snapshot.Layout);
            Console.WriteLine($"已恢复 {result.RestoredCount}/{result.CurrentIconCount} 个图标");
            return true;
        }

        return false;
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
        _trayItems = items;
        _tray.MenuProvider = () => BuildTrayItems();
    }

    private List<MenuItem> BuildTrayItems()
    {
        var groupHideItem = new MenuItem { Text = "按组隐藏图标" };
        groupHideItem.Children.AddRange(BuildGroupHideItems());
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
            new() { Text = "隐藏全部图标" },
            new() { Text = "显示全部图标" },
            groupHideItem,
            new() { IsSeparator = true },
            new() { Text = "自动守护", IsChecked = AppServices.Guard?.IsRunning == true },
            new() { Text = "开机自启", IsChecked = AppServices.IsAutoStartEnabled },
            new() { IsSeparator = true },
            new() { Text = "退出" }
        };
        return items;
    }

    private List<MenuItem> BuildGroupHideItems()
    {
        var items = new List<MenuItem> { new() { Text = "全部" } };
        foreach (var group in AppServices.Groups.Groups)
        {
            items.Add(new() { Text = group.Name });
        }

        return items;
    }

    private static List<MenuItem> _trayItems = [];

    private void OnTrayMenuClicked(int id, bool? isChecked)
    {
        var item = FindMenuItem(_trayItems, (uint)id);
        if (item == null)
        {
            return;
        }

        // 纯文本分发（NativeTrayIcon 按构建顺序分配 id，动态组子菜单使固定 id 不可靠）
        switch (item.Text)
        {
            case "打开主界面":
                ShowMainWindow();
                break;
            case "采集并保存布局":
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
            case "立即恢复上次布局":
                RestoreLatestFromTray();
                break;
            case "撤销上次恢复":
                UndoFromTray();
                break;
            case "扩展 extend":
                SwitchModeFromTray((int)Core.Model.DisplayMode.Extend);
                break;
            case "仅电脑屏幕 internal":
                SwitchModeFromTray((int)Core.Model.DisplayMode.Internal);
                break;
            case "复制 clone":
                SwitchModeFromTray((int)Core.Model.DisplayMode.Clone);
                break;
            case "仅第二屏幕 external":
                SwitchModeFromTray((int)Core.Model.DisplayMode.External);
                break;
            case "隐藏全部图标":
                HideIconsFromTray(AppServices.Visibility.Scan().Where(i => !i.IsHidden).Select(i => i.FullPath).ToList());
                break;
            case "显示全部图标":
                HideIconsFromTray(AppServices.Visibility.Scan().Where(i => i.IsHidden).Select(i => i.FullPath).ToList(), hide: false);
                break;
            case "全部":
                HideIconsFromTray(AppServices.Visibility.Scan().Where(i => !i.IsHidden).Select(i => i.FullPath).ToList());
                break;
            case "自动守护":
                if (AppServices.Guard != null)
                {
                    if (AppServices.Guard.IsRunning)
                    {
                        AppServices.Guard.Stop();
                    }
                    else
                    {
                        AppServices.Guard.Start();
                    }

                    BuildTrayMenu();
                }

                break;
            case "开机自启":
                AppServices.IsAutoStartEnabled = !AppServices.IsAutoStartEnabled;
                BuildTrayMenu();
                break;
            case "退出":
                Exit();
                break;
            default:
                // 按组隐藏：组名子项 → 组内图标（名称归一化键 → 桌面路径）
                var group = AppServices.Groups.Groups.FirstOrDefault(g => g.Name == item.Text);
                if (group != null)
                {
                    var keys = new HashSet<string>(AppServices.Groups.IconsIn(group.Id),
                        StringComparer.OrdinalIgnoreCase);
                    var paths = AppServices.Visibility.Scan()
                        .Where(i => !i.IsHidden && keys.Contains(NameNormalizer.Normalize(i.Name)))
                        .Select(i => i.FullPath).ToList();
                    HideIconsFromTray(paths);
                }

                break;
        }
    }

    private static MenuItem? FindMenuItem(IReadOnlyList<MenuItem> items, uint id)
    {
        foreach (var item in items)
        {
            if (item.Id == id)
            {
                return item;
            }

            if (item.Children.Count > 0 && FindMenuItem(item.Children, id) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>托盘批量显隐（直接执行 + 气泡通知；显隐可逆，无需确认）。</summary>
    private void HideIconsFromTray(IReadOnlyList<string> paths, bool hide = true)
    {
        try
        {
            var result = hide
                ? AppServices.Visibility.Hide(paths)
                : AppServices.Visibility.Show(paths);
            if (result.Success == 0)
            {
                _tray?.ShowBalloon(hide ? "没有可隐藏的图标" : "没有已隐藏的图标", "桌面无对应状态图标。");
                return;
            }

            _tray?.ShowBalloon(hide ? "已隐藏" : "已显示",
                hide
                    ? $"已隐藏 {result.Success} 个图标（托盘可一键显示）"
                    : $"已显示 {result.Success} 个图标（位置已还原）");
        }
        catch (Exception ex)
        {
            _tray?.ShowBalloon(hide ? "隐藏失败" : "显示失败", ex.Message, true);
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

    /// <summary>重新运行首启引导（设置页入口；与启动条件无关，任何时候可重放）。</summary>
    public void ShowFirstRunWizardPublic() => _ = ShowFirstRunWizardAsync();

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
