using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using DesktopLayoutManager.Core.Display;
using DesktopLayoutManager.Core.Services;
using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.App.Wpf.Interop;

namespace DesktopLayoutManager.App.Wpf;

/// <summary>WPF 入口：CLI 命令 → 单实例 → 托盘 + 守护 → 主窗口。</summary>
public partial class App : Application
{
    private MainWindow? _window;
    private NativeTrayIcon? _tray;
    private Mutex? _singleInstanceMutex;

    /// <summary>主窗口根元素（主题切换用）。</summary>
    public static FrameworkElement? RootElement { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        // CLI 命令模式：跳过单实例，执行后退出
        if (TryRunCli(e.Args))
        {
            Shutdown();
            return;
        }

        // 单实例（守护 + 托盘要求）
        _singleInstanceMutex = new Mutex(true, "DesktopLayoutManager.SingleInstance", out bool isNew);
        if (!isNew)
        {
            Shutdown();
            return;
        }

        base.OnStartup(e);

        _window = new MainWindow();
        RootElement = _window.Content as FrameworkElement;
        _window.Show();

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

        // 首启引导
        if (!AppServices.Settings.FirstRunDone && AppServices.SnapshotStore.List().Count == 0)
        {
            _ = ShowFirstRunWizardAsync();
        }
    }

    /// <summary>重新运行首启引导（设置页入口）。</summary>
    public void ShowFirstRunWizardPublic() => _ = ShowFirstRunWizardAsync();

    /// <summary>三步引导：说明 → 采集首个快照 → 完成。</summary>
    private static async Task ShowFirstRunWizardAsync()
    {
        var intro = MessageBox.Show(
            "本工具守护您的桌面图标布局：Win+P 切换显示模式后，自动把图标恢复到原来的位置。\n\n点击「确定」采集当前布局作为第一个快照。",
            "欢迎使用 DesktopLayoutManager",
            MessageBoxButton.OKCancel, MessageBoxImage.Information);
        if (intro != MessageBoxResult.OK)
        {
            return;
        }

        try
        {
            var snapshot = AppServices.Capture.Capture($"布局 {DateTime.Now:yyyy-MM-dd HH:mm}");
            AppServices.SnapshotStore.Save(snapshot);
            MessageBox.Show($"已采集 {snapshot.Layout.Icons.Count} 个图标。\n守护已启动：显示模式切换后自动恢复，托盘与主界面可随时操作。",
                "完成", MessageBoxButton.OK, MessageBoxImage.Information);
            if (MessageBox.Show("以后不再显示此引导？", "首启引导",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                AppServices.Settings.FirstRunDone = true;
                AppServices.Settings.Save();
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"采集失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        AppServices.Guard?.Dispose();
        _tray?.Dispose();
        base.OnExit(e);
    }

    /// <summary>命令行命令模式：--capture / --restore（与 WinUI 版一致）。</summary>
    private static bool TryRunCli(string[] args)
    {
        if (Array.IndexOf(args, "--clean-display-cache") >= 0)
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
                Console.WriteLine($"已删除 {deleted.Count}/{preview.Count} 个缓存条目。备份目录：{backupDir}");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"清理失败：{ex.Message}");
            }

            return true;
        }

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
        _tray?.ShowBalloon("DesktopLayoutManager 守护", notification.Message, notification.IsError);
    }

    // ---------- 托盘 ----------

    private void BuildTrayMenu()
    {
        if (_tray == null)
        {
            return;
        }

        var groupHideItem = new MenuItem { Text = "按组隐藏图标" };
        groupHideItem.Children.AddRange(BuildGroupHideItems());
        _tray.MenuProvider = () =>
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
                new() { Text = "隐藏全部图标" },
                new() { Text = "显示全部图标" },
                groupHideItem,
                new() { IsSeparator = true },
                new() { Text = "自动守护", IsChecked = AppServices.Guard?.IsRunning == true },
                new() { Text = "开机自启", IsChecked = AppServices.IsAutoStartEnabled },
                new() { IsSeparator = true },
                new() { Text = "退出" }
            };
            _trayItems = items; // 供点击反查（文本分发）
            return items;
        };
    }

    private static List<MenuItem> BuildGroupHideItems()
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

        // 纯文本分发（与 WinUI 版一致；动态组子菜单使固定 id 不可靠）
        switch (item.Text)
        {
            case "打开主界面":
                if (_window != null)
                {
                    _window.Show();
                    _window.Activate();
                }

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
                SwitchModeFromTray(DisplayMode.Extend);
                break;
            case "仅电脑屏幕 internal":
                SwitchModeFromTray(DisplayMode.Internal);
                break;
            case "复制 clone":
                SwitchModeFromTray(DisplayMode.Clone);
                break;
            case "仅第二屏幕 external":
                SwitchModeFromTray(DisplayMode.External);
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
                Shutdown();
                break;
            default:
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

    private void SwitchModeFromTray(DisplayMode mode)
    {
        try
        {
            var switcher = new DisplaySwitcher();
            switcher.Switch(mode, 8);
            var topology = LayoutCaptureService.BuildTopology(ScreenProbe.ReadScreens());
            var icons = AppServices.ListView.ReadIcons();
            var grid = LayoutCaptureService.InferGrid(icons);
            var matched = AppServices.SnapshotStore.FindBestMatch(grid, topology, mode);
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
}
