using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using DesktopLayoutManager.Core.Display;
using DesktopLayoutManager.Core.IconLayouts;
using DesktopLayoutManager.Core.Interop;
using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.Core.Registry;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.App;

public partial class MainWindow : Window
{
    private static readonly string AppData =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopLayoutManager");

    private static readonly string SnapshotsDir = Path.Combine(AppData, "snapshots");
    private static readonly string BackupsDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "desktop-layout-backups");

    private readonly DesktopListView _listView = new();
    private readonly ShellBagStore _shellBag = new();
    private readonly SnapshotStore _store = new(SnapshotsDir);
    private readonly LayoutCaptureService _capture;
    private readonly LayoutRestoreService _restore;
    private readonly BackupService _backup;
    private readonly DisplaySwitcher _switcher = new();

    private Snapshot? _selected;

    public MainWindow()
    {
        InitializeComponent();
        _capture = new LayoutCaptureService(_listView, _shellBag);
        _restore = new LayoutRestoreService(_listView);
        _backup = new BackupService(BackupsDir);
        ModeCombo.SelectedIndex = 0;
        ActivePatternsBox.Text = string.Join(",", DetectActiveMonitorPatterns());
        RefreshSnapshots();
    }

    /// <summary>从 Enum\DISPLAY 探测活动显示器标识（如 LEN9053）。</summary>
    private static IEnumerable<string> DetectActiveMonitorPatterns()
    {
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\DISPLAY");
        if (key == null)
        {
            yield break;
        }

        foreach (var name in key.GetSubKeyNames())
        {
            yield return name;
        }
    }

    private void RefreshSnapshots()
    {
        SnapshotsGrid.ItemsSource = _store.List().Select(s => new SnapshotRow
        {
            Id = s.Id,
            Name = s.Name,
            CreatedAt = s.CreatedAt,
            IconCount = s.Layout.Icons.Count,
            GridLabel = s.Layout.Grid.Label,
            TopologyKey = s.Topology.Key
        }).ToList();
        StatusBarText.Text = $"共 {_store.List().Count} 个快照";
    }

    private void CaptureButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string name = string.IsNullOrWhiteSpace(SnapshotNameBox.Text)
                ? $"布局 {DateTime.Now:yyyy-MM-dd HH:mm}"
                : SnapshotNameBox.Text.Trim();
            var snapshot = _capture.Capture(name);
            string path = _store.Save(snapshot);
            StatusText.Text = $"已保存 {snapshot.Layout.Icons.Count} 个图标到 {path}";
            RefreshSnapshots();
        }
        catch (Exception ex)
        {
            ShowError("采集失败", ex);
        }
    }

    private void RestoreButton_Click(object sender, RoutedEventArgs e)
    {
        if (SnapshotsGrid.SelectedItem is not SnapshotRow row)
        {
            MessageBox.Show("请先选择要恢复的快照。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var snapshot = _store.Load(row.Id);
        if (snapshot == null)
        {
            MessageBox.Show("快照文件不存在。", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        try
        {
            var result = _restore.Restore(snapshot.Layout);
            StatusText.Text = $"恢复完成：{result.RestoredCount}/{result.CurrentIconCount} 个图标；缺失 {result.Missing.Count} 个（{string.Join("、", result.Missing.Take(5))}）";
            MessageBox.Show(
                $"恢复 {result.RestoredCount}/{result.CurrentIconCount} 个图标。\n" +
                (result.Missing.Count > 0 ? $"缺失 {result.Missing.Count} 个：{string.Join("、", result.Missing.Take(10))}\n" : "") +
                (result.UnmatchedTargets.Count > 0 ? $"快照中未找到 {result.UnmatchedTargets.Count} 个目标（图标已被删除）。" : ""),
                "恢复结果", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            ShowError("恢复失败", ex);
        }
    }

    private void DeleteButton_Click(object sender, RoutedEventArgs e)
    {
        if (SnapshotsGrid.SelectedItem is not SnapshotRow row)
        {
            return;
        }

        _store.Delete(row.Id);
        RefreshSnapshots();
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e) => RefreshSnapshots();

    private void SwitchModeButton_Click(object sender, RoutedEventArgs e)
    {
        if (ModeCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string mode)
        {
            return;
        }

        var displayMode = mode switch
        {
            "internal" => DisplayMode.Internal,
            "clone" => DisplayMode.Clone,
            "extend" => DisplayMode.Extend,
            "external" => DisplayMode.External,
            _ => DisplayMode.Extend
        };

        if (!int.TryParse(DelayBox.Text, out int delay) || delay < 0 || delay > 120)
        {
            delay = 8;
        }

        try
        {
            StatusBarText.Text = $"正在切换到 {mode}，等待 {delay} 秒…";
            _switcher.Switch(displayMode, delay);

            // 按当前拓扑自动匹配快照
            var topology = LayoutCaptureService.BuildTopology(ScreenProbe.ReadScreens());
            var matched = _store.MatchByTopology(topology);
            if (matched != null)
            {
                var result = _restore.Restore(matched.Layout);
                StatusBarText.Text = $"模式切换完成，已自动恢复「{matched.Name}」：{result.RestoredCount}/{result.CurrentIconCount} 个图标";
            }
            else
            {
                StatusBarText.Text = "模式切换完成，当前拓扑无匹配快照，未自动恢复。";
            }
        }
        catch (Exception ex)
        {
            ShowError("切换失败", ex);
        }
    }

    private void PreviewCleanButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var cleaner = new DisplayCacheCleaner { ActivePatterns = ParsePatterns() };
            var entries = cleaner.DryRun();
            StatusText.Text = $"预览：将删除 {entries.Count} 个条目（{entries[0].Root} 等）";
            MessageBox.Show(
                string.Join(Environment.NewLine, entries.Take(30).Select(x => $"{x.Root}\\{x.Name}")) +
                (entries.Count > 30 ? $"\n…共 {entries.Count} 条" : ""),
                $"将删除 {entries.Count} 个缓存条目", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            ShowError("预览失败", ex);
        }
    }

    private void CleanButton_Click(object sender, RoutedEventArgs e)
    {
        // 非管理员时提权重启自身执行清理
        if (!IsAdministrator())
        {
            var result = MessageBox.Show("显示器缓存清理需要管理员权限，将以管理员身份重新启动程序。是否继续？",
                "需要提权", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (result != MessageBoxResult.Yes)
            {
                return;
            }

            RelaunchAsAdmin("--clean-display-cache");
            return;
        }

        try
        {
            var cleaner = new DisplayCacheCleaner { ActivePatterns = ParsePatterns() };
            var preview = cleaner.DryRun();
            var confirmed = MessageBox.Show($"将删除 {preview.Count} 个缓存条目。继续？", "确认清理",
                MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirmed != MessageBoxResult.Yes)
            {
                return;
            }

            string backupDir = _backup.CreateBackup();
            var deleted = cleaner.Clean();
            StatusText.Text = $"已删除 {deleted.Count} 个条目；备份在 {backupDir}";
            MessageBox.Show($"已删除 {deleted.Count} 个条目。\n备份目录：{backupDir}", "清理完成",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            ShowError("清理失败", ex);
        }
    }

    private void DiagnoseButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var layoutBytes = _shellBag.ReadIconLayouts();
            if (layoutBytes == null)
            {
                DiagnoseBox.Text = "注册表中不存在 IconLayouts 值。";
                return;
            }

            var parsed = IconLayoutsParser.Parse(layoutBytes);
            var sb = new StringBuilder();
            sb.AppendLine($"原始字节数：{layoutBytes.Length}");
            sb.AppendLine($"头部图标数：{parsed.IconCount}");
            sb.AppendLine($"记录数：{parsed.Records.Count}（名称 + 后缀）");
            sb.AppendLine($"网格：{(parsed.Grid == null ? "未识别" : parsed.Grid.Label)}，索引 {parsed.GridIndex}");
            sb.AppendLine($"坐标表：{parsed.Coordinates.Count} 条，{(parsed.IsTruncated ? "已截断（进行中的写入）" : "完整")}");
            sb.AppendLine($"网格标签：{string.Join(", ", parsed.GridLabels)}");
            sb.AppendLine();
            sb.AppendLine(_shellBag.ReadViewState() is { } v ? ShellBagStore.FormatViewState(v) : "");
            sb.AppendLine("--- 前 20 条记录 ---");
            foreach (var r in parsed.Records.Take(20))
            {
                sb.AppendLine($"{r.Index,3}  {r.Name}   [{r.Suffix}]");
            }

            DiagnoseBox.Text = sb.ToString();
        }
        catch (Exception ex)
        {
            ShowError("诊断失败", ex);
        }
    }

    private void BackupButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string dir = _backup.CreateBackup();
            StatusText.Text = $"备份完成：{dir}";
            MessageBox.Show($"备份目录：{dir}", "备份完成", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            ShowError("备份失败", ex);
        }
    }

    private string[] ParsePatterns() =>
        ActivePatternsBox.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool IsAdministrator() =>
        new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    private static void RelaunchAsAdmin(string argument)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = Environment.ProcessPath!,
            Arguments = argument,
            UseShellExecute = true,
            Verb = "runas"
        });
    }

    /// <summary>提权实例的清理入口。</summary>
    public void RunCleanDisplayCacheAndExit()
    {
        try
        {
            var cleaner = new DisplayCacheCleaner { ActivePatterns = DetectActiveMonitorPatterns().ToArray() };
            var preview = cleaner.DryRun();
            string backupDir = _backup.CreateBackup();
            var deleted = cleaner.Clean();
            MessageBox.Show($"已删除 {deleted.Count}/{preview.Count} 个缓存条目。\n备份目录：{backupDir}",
                "清理完成", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            ShowError("清理失败", ex);
        }

        Application.Current.Shutdown();
    }

    private void ShowError(string title, Exception ex)
    {
        StatusText.Text = $"{title}：{ex.Message}";
        MessageBox.Show(ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private sealed record SnapshotRow
    {
        public string Id { get; init; } = "";
        public string Name { get; init; } = "";
        public DateTimeOffset CreatedAt { get; init; }
        public int IconCount { get; init; }
        public string GridLabel { get; init; } = "";
        public string TopologyKey { get; init; } = "";
    }
}
