using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using System.Windows;
using WpfMessageBox = System.Windows.MessageBox;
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
    private readonly DesktopListView _listView = new();
    private readonly ShellBagStore _shellBag = new();
    private readonly SnapshotStore _store = new(App.SnapshotsDirectory);
    private readonly LayoutCaptureService _capture;
    private readonly LayoutRestoreService _restore;
    private readonly BackupService _backup;
    private readonly ExportBundleService _exporter;
    private readonly CacheResetService _cacheReset;
    private readonly DisplaySwitcher _switcher = new();
    private readonly Settings _settings = Settings.Load();

    private IconLayoutsEditor? _editor;

    public MainWindow()
    {
        InitializeComponent();
        _capture = new LayoutCaptureService(_listView, _shellBag);
        _restore = new LayoutRestoreService(_listView);
        _backup = new BackupService(App.BackupsDirectory);
        _exporter = new ExportBundleService(_shellBag, _backup);
        _cacheReset = new CacheResetService(_shellBag, _backup);
        ModeCombo.SelectedIndex = 0;
        ModeOverrideCombo.SelectedIndex = 0;
        ActivePatternsBox.Text = string.Join(",", DisplayCacheCleaner.DetectActivePatterns());
        LoadSettings();
        RefreshSnapshots();
    }

    /// <summary>守护通知回显（App 调用）。</summary>
    public void OnGuardNotification(string message)
    {
        StatusBarText.Text = message;
    }

    private void LoadSettings()
    {
        GuardEnabledBox.IsChecked = true; // 托盘菜单为准；此处仅展示
        AutoStartBox.IsChecked = App.IsAutoStartEnabled;
        StabilitySamplesBox.Text = _settings.StabilitySamples.ToString();
        StabilityTimeoutBox.Text = _settings.StabilityTimeoutSeconds.ToString();
        MinRatioBox.Text = _settings.MinMatchRatio.ToString("0.00");
        MaxDeviationBox.Text = _settings.MaxCountDeviation.ToString("0.00");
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
            ModeOverrideLabel = s.DisplayModeOverride?.ToString() ?? "无",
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
            var overrideMode = (ModeOverrideCombo.SelectedItem as ComboBoxItem)?.Tag as string;
            if (!string.IsNullOrEmpty(overrideMode))
            {
                snapshot = snapshot with
                {
                    DisplayModeOverride = overrideMode switch
                    {
                        "internal" => DisplayMode.Internal,
                        "clone" => DisplayMode.Clone,
                        "extend" => DisplayMode.Extend,
                        "external" => DisplayMode.External,
                        _ => null
                    }
                };
            }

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
        var snapshot = SelectedSnapshot();
        if (snapshot == null)
        {
            return;
        }

        try
        {
            var result = _restore.Restore(snapshot.Layout);
            StatusText.Text = $"恢复完成：{result.RestoredCount}/{result.CurrentIconCount} 个图标；缺失 {result.Missing.Count} 个";
            WpfMessageBox.Show(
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

    private void ExportButton_Click(object sender, RoutedEventArgs e)
    {
        var snapshot = SelectedSnapshot();
        if (snapshot == null)
        {
            return;
        }

        try
        {
            string dir = _exporter.Export(snapshot);
            StatusText.Text = $"导出完成：{dir}";
            WpfMessageBox.Show($"导出目录：{dir}", "导出完成", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            ShowError("导出失败", ex);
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

    private Snapshot? SelectedSnapshot()
    {
        if (SnapshotsGrid.SelectedItem is not SnapshotRow row)
        {
            WpfMessageBox.Show("请先选择要操作快照。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return null;
        }

        return _store.Load(row.Id);
    }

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

            var topology = LayoutCaptureService.BuildTopology(ScreenProbe.ReadScreens());
            var currentIcons = _listView.ReadIcons();
            var grid = LayoutCaptureService.InferGrid(currentIcons);
            var matched = _store.FindBestMatch(grid, topology, displayMode);
            if (matched != null)
            {
                var result = _restore.Restore(matched.Layout);
                StatusBarText.Text = $"模式切换完成，已自动恢复「{matched.Name}」：{result.RestoredCount}/{result.CurrentIconCount} 个图标";
            }
            else
            {
                StatusBarText.Text = "模式切换完成，当前拓扑/网格无匹配快照，未自动恢复。";
            }
        }
        catch (Exception ex)
        {
            ShowError("切换失败", ex);
        }
    }

    private void CacheResetButton_Click(object sender, RoutedEventArgs e)
    {
        var confirm = WpfMessageBox.Show(
            "将执行：备份 → 停止 Explorer → 删除桌面布局缓存键（保留视图值）→ 重启 Explorer。\n桌面会短暂消失，失败自动回滚。继续？",
            "缓存重置", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            var result = _cacheReset.Reset();
            StatusText.Text = result.Message;
            WpfMessageBox.Show(result.Message, result.Succeeded ? "重置完成" : "重置失败",
                MessageBoxButton.OK, result.Succeeded ? MessageBoxImage.Information : MessageBoxImage.Error);
        }
        catch (Exception ex)
        {
            ShowError("缓存重置异常", ex);
        }
    }

    private void PreviewCleanButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var cleaner = new DisplayCacheCleaner { ActivePatterns = ParsePatterns() };
            var entries = cleaner.DryRun();
            StatusText.Text = $"预览：将删除 {entries.Count} 个条目";
            WpfMessageBox.Show(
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
        if (!IsAdministrator())
        {
            var result = WpfMessageBox.Show("显示器缓存清理需要管理员权限，将以管理员身份重新启动程序。是否继续？",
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
            var confirmed = WpfMessageBox.Show($"将删除 {preview.Count} 个缓存条目。继续？", "确认清理",
                MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirmed != MessageBoxResult.Yes)
            {
                return;
            }

            string backupDir = _backup.CreateBackup();
            var deleted = cleaner.Clean();
            StatusText.Text = $"已删除 {deleted.Count} 个条目；备份在 {backupDir}";
            WpfMessageBox.Show($"已删除 {deleted.Count} 个条目。\n备份目录：{backupDir}", "清理完成",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            ShowError("清理失败", ex);
        }
    }

    // ---------- IconLayouts 字节编辑 ----------

    private void EditorLoadButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _editor = IconLayoutsEditor.FromRegistry(_shellBag, _backup);
            RefreshEditorGrid();
            EditorInfo.Text = $"{_editor.Data.Records.Count} 条记录，{_editor.Data.Coordinates.Count} 条坐标，网格 {_editor.Data.Grid?.Label ?? "?"}";
            EditorGridBox.Text = _editor.Data.Grid?.Label.Replace("x", "x") ?? "";
            EditorHexBox.Text = _editor.ToHex();
            EditorStatus.Text = "";
        }
        catch (Exception ex)
        {
            ShowError("载入失败", ex);
        }
    }

    private void RefreshEditorGrid()
    {
        if (_editor == null)
        {
            return;
        }

        int rows = Math.Max(_editor.Data.Grid?.Rows ?? 0, 1);
        var coords = _editor.Data.Coordinates.ToDictionary(c => c.Index);
        EditorGrid.ItemsSource = _editor.Data.Records.Select(r =>
        {
            coords.TryGetValue(r.Index, out var c);
            return new EditorRow
            {
                Index = r.Index,
                Name = r.Name,
                Suffix = r.Suffix.Trim(),
                Column = c.Index == r.Index ? (int)Math.Round(c.X) : 0,
                Row = c.Index == r.Index ? c.RowOf(rows) : 0
            };
        }).ToList();
    }

    private int EditorIndex()
    {
        if (!int.TryParse(EditorIndexBox.Text, out int index))
        {
            throw new FormatException("索引必须为数字。");
        }

        return index;
    }

    private void EditorRenameButton_Click(object sender, RoutedEventArgs e)
    {
        if (_editor == null)
        {
            return;
        }

        try
        {
            var result = _editor.RenameRecord(EditorIndex(), EditorNameBox.Text.Trim());
            AfterEditorOp(result.Summary);
        }
        catch (Exception ex)
        {
            ShowError("改名失败", ex);
        }
    }

    private void EditorCoordButton_Click(object sender, RoutedEventArgs e)
    {
        if (_editor == null)
        {
            return;
        }

        try
        {
            int col = int.Parse(EditorColBox.Text);
            int row = int.Parse(EditorRowBox.Text);
            var result = _editor.SetCoordinate(EditorIndex(), col, row);
            AfterEditorOp(result.Summary);
        }
        catch (Exception ex)
        {
            ShowError("设置坐标失败", ex);
        }
    }

    private void EditorAddButton_Click(object sender, RoutedEventArgs e)
    {
        if (_editor == null)
        {
            return;
        }

        try
        {
            var result = _editor.AddRecord(
                string.IsNullOrWhiteSpace(EditorNameBox.Text) ? $"新图标{DateTime.Now:HHmmss}.lnk" : EditorNameBox.Text.Trim(),
                IconKind.Item,
                int.TryParse(EditorColBox.Text, out int col) ? col : 0,
                int.TryParse(EditorRowBox.Text, out int row) ? row : 0);
            AfterEditorOp(result.Summary);
        }
        catch (Exception ex)
        {
            ShowError("添加失败", ex);
        }
    }

    private void EditorRemoveButton_Click(object sender, RoutedEventArgs e)
    {
        if (_editor == null)
        {
            return;
        }

        try
        {
            var result = _editor.RemoveRecord(EditorIndex());
            AfterEditorOp(result.Summary);
        }
        catch (Exception ex)
        {
            ShowError("删除失败", ex);
        }
    }

    private void EditorGridButton_Click(object sender, RoutedEventArgs e)
    {
        if (_editor == null)
        {
            return;
        }

        try
        {
            var parts = EditorGridBox.Text.Split('x');
            var result = _editor.SetGrid(int.Parse(parts[0]), int.Parse(parts[1]));
            AfterEditorOp(result.Summary);
        }
        catch (Exception ex)
        {
            ShowError("设置网格失败", ex);
        }
    }

    private void EditorHexButton_Click(object sender, RoutedEventArgs e)
    {
        if (_editor == null)
        {
            return;
        }

        try
        {
            var result = _editor.EditRaw(EditorHexBox.Text);
            AfterEditorOp(result.Summary);
        }
        catch (Exception ex)
        {
            ShowError("原始编辑失败", ex);
        }
    }

    private void EditorWriteButton_Click(object sender, RoutedEventArgs e)
    {
        if (_editor == null)
        {
            return;
        }

        var confirm = WpfMessageBox.Show(
            "将把编辑后的字节写回注册表 IconLayouts（自动备份原值）。\n该格式未公开，Explorer 可能忽略或覆盖写回值，属于实验性功能。继续？",
            "实验性写入", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            string backupDir = _editor.WriteToRegistry();
            EditorStatus.Text = $"已写回 {_editor.Bytes.Length} 字节；备份在 {backupDir}";
            StatusText.Text = "IconLayouts 已写回注册表（重启 Explorer 后可能生效）。";
        }
        catch (Exception ex)
        {
            ShowError("写回失败", ex);
        }
    }

    private void AfterEditorOp(string summary)
    {
        RefreshEditorGrid();
        EditorHexBox.Text = _editor!.ToHex();
        EditorStatus.Text = summary;
        StatusText.Text = summary;
    }

    // ---------- 设置 ----------

    private void GuardEnabledBox_Changed(object sender, RoutedEventArgs e)
    {
        // 守护开关以托盘菜单为准；这里仅同步显示
    }

    private void SaveSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _settings.StabilitySamples = int.Parse(StabilitySamplesBox.Text);
            _settings.StabilityTimeoutSeconds = int.Parse(StabilityTimeoutBox.Text);
            _settings.MinMatchRatio = double.Parse(MinRatioBox.Text);
            _settings.MaxCountDeviation = double.Parse(MaxDeviationBox.Text);
            _settings.Save();
            App.IsAutoStartEnabled = AutoStartBox.IsChecked == true;
            StatusText.Text = "设置已保存（守护参数将在下次启动守护时生效）。";
        }
        catch (Exception ex)
        {
            ShowError("保存设置失败", ex);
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
            var cleaner = new DisplayCacheCleaner { ActivePatterns = DisplayCacheCleaner.DetectActivePatterns().ToArray() };
            var preview = cleaner.DryRun();
            string backupDir = _backup.CreateBackup();
            var deleted = cleaner.Clean();
            WpfMessageBox.Show($"已删除 {deleted.Count}/{preview.Count} 个缓存条目。\n备份目录：{backupDir}",
                "清理完成", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            ShowError("清理失败", ex);
        }

        System.Windows.Application.Current.Shutdown();
    }

    private void ShowError(string title, Exception ex)
    {
        StatusText.Text = $"{title}：{ex.Message}";
        WpfMessageBox.Show(ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private sealed record SnapshotRow
    {
        public string Id { get; init; } = "";
        public string Name { get; init; } = "";
        public DateTimeOffset CreatedAt { get; init; }
        public int IconCount { get; init; }
        public string GridLabel { get; init; } = "";
        public string ModeOverrideLabel { get; init; } = "";
        public string TopologyKey { get; init; } = "";
    }

    private sealed record EditorRow
    {
        public int Index { get; init; }
        public string Name { get; init; } = "";
        public string Suffix { get; init; } = "";
        public int Column { get; init; }
        public int Row { get; init; }
    }
}
