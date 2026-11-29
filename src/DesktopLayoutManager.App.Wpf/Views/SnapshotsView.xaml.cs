using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DesktopLayoutManager.App.Wpf.Controls;
using DesktopLayoutManager.App.Wpf.Services;
using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.Core.Presentation;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.App.Wpf.Views;

/// <summary>快照页（WPF 版）：快照列表、画布预览、拖拽即改桌面、导出、截图对照。</summary>
public partial class SnapshotsView : UserControl
{
    private sealed record SnapshotRow(string Id, string Name, string Detail);

    private readonly IconImageService _icons;
    private Snapshot? _current;
    private LayoutGeometry? _geometry;

    /// <summary>上一次拖拽的前后现场（按名称+原像素），供「撤销本次拖拽」精确回退。</summary>
    private (string Name, int X, int Y)? _lastDrag;

    public SnapshotsView()
    {
        InitializeComponent();
        _icons = new IconImageService(Dispatcher);
        PreviewCanvas.AllowDrag = false; // 预览只读：拖拽不写桌面（按住 Ctrl 可临时放行）
        PreviewCanvas.IconDropped += OnIconDropped;
        SizeChanged += (_, _) => PreviewCanvas.FitToView();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        RefreshList();
        UpdateSelectionState();
    }

    private void RefreshList()
    {
        SnapshotsList.ItemsSource = AppServices.SnapshotStore.List().Select(s => new SnapshotRow(
            s.Id,
            s.Name,
            $"{s.Layout.Icons.Count} 个图标 · 网格 {s.Layout.Grid.Label} · {s.CreatedAt:yyyy-MM-dd HH:mm}")).ToList();
    }

    /// <summary>选择驱动：未选中快照时禁用依赖所选的操作，并显示预览空态。</summary>
    private void UpdateSelectionState()
    {
        var state = SnapshotActionState.From(SnapshotsList.SelectedItem is SnapshotRow, _lastDrag != null);
        RestoreButton.IsEnabled = state.CanRestore;
        ExportButton.IsEnabled = state.CanExport;
        ScreenshotToggle.IsEnabled = state.CanToggleScreenshot;
        RevertButton.IsEnabled = state.CanRevertDrag;
        DeleteButton.IsEnabled = state.CanDelete;
        PreviewEmpty.Visibility = state.ShowPreviewEmpty ? Visibility.Visible : Visibility.Collapsed;

        if (!state.HasSelection)
        {
            _current = null;
            PreviewCanvas.Clear();
            ScreenshotImage.Visibility = Visibility.Collapsed;
        }
    }

    private void SnapshotsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateSelectionState();
        if (SnapshotsList.SelectedItem is not SnapshotRow row)
        {
            return;
        }

        var snapshot = AppServices.SnapshotStore.Load(row.Id);
        if (snapshot == null)
        {
            return;
        }

        _current = snapshot;
        _ = RenderPreviewAsync(snapshot);
    }

    private async Task RenderPreviewAsync(Snapshot snapshot)
    {
        PreviewEmpty.Visibility = Visibility.Collapsed;
        ScreenshotImage.Visibility = Visibility.Collapsed;
        PreviewCanvas.Visibility = Visibility.Visible;

        _geometry = LayoutGeometryCalculator.Calculate(snapshot.Layout);
        var liveIcons = AppServices.Desktop.ReadIcons();
        var liveNames = liveIcons.Select(i => i.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        PreviewCanvas.GridColumns = Math.Max(snapshot.Layout.Grid.Columns, 1);
        PreviewCanvas.GridRows = Math.Max(snapshot.Layout.Grid.Rows, 1);

        var items = new List<IconCanvasItem>(snapshot.Layout.Icons.Count);
        foreach (var icon in snapshot.Layout.Icons)
        {
            var image = await _icons.GetIconAsync(icon.Name);
            items.Add(new IconCanvasItem(icon.Name, icon.Column, icon.Row, image,
                IsMissing: !liveNames.Contains(icon.Name)));
        }

        PreviewCanvas.Rebuild(items);
        PreviewCanvas.FitToView();
    }

    private void OnIconDropped(string name, int col, int row)
    {
        if (_current == null || _geometry == null)
        {
            return;
        }

        try
        {
            var target = _geometry.CellRect(col, row);
            var liveIcons = AppServices.Desktop.ReadIcons();
            var live = liveIcons.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));
            if (live != null)
            {
                _lastDrag = (live.Name, live.X, live.Y); // 记录拖拽前位置，供一键回退
                AppServices.Desktop.SetPositions([(live.Token, (int)target.X, (int)target.Y)]);
                AppServices.History.Append($"拖拽调整「{name}」→ 列 {col} 行 {row}");
                ShowStatus($"已直接修改桌面：「{name}」→ 列 {col} 行 {row}。可点「撤销本次拖拽」回退到快照布局。");
            }
        }
        catch (Exception ex)
        {
            AppServices.History.Append($"拖拽失败：{ex.Message}", GuardEventLevel.Error);
            ShowStatus($"拖拽失败：{ex.Message}", isError: true);
        }

        if (_current != null)
        {
            _ = RenderPreviewAsync(_current);
        }
    }

    private void Capture_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string name = string.IsNullOrWhiteSpace(SnapshotNameBox.Text)
                ? $"布局 {DateTime.Now:yyyy-MM-dd HH:mm}"
                : SnapshotNameBox.Text.Trim();
            var snapshot = AppServices.Capture.Capture(name);
            if (ModeOverrideCombo.SelectedItem is ComboBoxItem item && item.Tag is string mode && !string.IsNullOrEmpty(mode))
            {
                snapshot = snapshot with
                {
                    DisplayModeOverride = mode switch
                    {
                        "internal" => DisplayMode.Internal,
                        "clone" => DisplayMode.Clone,
                        "extend" => DisplayMode.Extend,
                        "external" => DisplayMode.External,
                        _ => null
                    }
                };
            }

            AppServices.SnapshotStore.Save(snapshot);
            RefreshList();
        }
        catch (Exception ex)
        {
            AppServices.History.Append($"采集失败：{ex.Message}", GuardEventLevel.Error);
        }
    }

    private Snapshot? SelectedSnapshot() =>
        SnapshotsList.SelectedItem is SnapshotRow row ? AppServices.SnapshotStore.Load(row.Id) : null;

    private void Restore_Click(object sender, RoutedEventArgs e) => RestoreSnapshot(SelectedSnapshot());

    private void RestoreSnapshot(Snapshot? snapshot)
    {
        if (snapshot == null)
        {
            return;
        }

        try
        {
            AppServices.Undo.Save(AppServices.Capture.Capture("撤销快照"));
            var result = AppServices.Restore.Restore(snapshot.Layout);
            AppServices.History.Append($"恢复「{snapshot.Name}」：{result.RestoredCount}/{result.CurrentIconCount} 个图标", GuardEventLevel.Success);
            _ = RenderPreviewAsync(snapshot);
        }
        catch (Exception ex)
        {
            AppServices.History.Append($"恢复失败：{ex.Message}", GuardEventLevel.Error);
        }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var snapshot = SelectedSnapshot();
        if (snapshot == null)
        {
            return;
        }

        try
        {
            string dir = AppServices.Export.Export(snapshot);
            AppServices.History.Append($"导出「{snapshot.Name}」→ {dir}", GuardEventLevel.Success);
        }
        catch (Exception ex)
        {
            AppServices.History.Append($"导出失败：{ex.Message}", GuardEventLevel.Error);
        }
    }

    private void ScreenshotToggle_Click(object sender, RoutedEventArgs e)
    {
        if (ScreenshotToggle.IsChecked == true)
        {
            var screenshot = ScreenCaptureService.Capture(0, 0, 1536, 864);
            if (screenshot != null)
            {
                ScreenshotImage.Source = screenshot;
                ScreenshotImage.Visibility = Visibility.Visible;
                PreviewCanvas.Visibility = Visibility.Collapsed;
            }
            else
            {
                ScreenshotToggle.IsChecked = false;
                AppServices.History.Append("截图失败", GuardEventLevel.Error);
            }
        }
        else
        {
            ScreenshotImage.Visibility = Visibility.Collapsed;
            PreviewCanvas.Visibility = Visibility.Visible;
        }
    }

    /// <summary>撤销上一次拖拽：只把那一个图标放回拖拽前的位置（不影响其它图标）。</summary>
    private void RevertDrag_Click(object sender, RoutedEventArgs e)
    {
        if (_lastDrag is not { } undo)
        {
            ShowStatus("没有可撤销的拖拽。");
            return;
        }

        try
        {
            var live = AppServices.Desktop.ReadIcons()
                .FirstOrDefault(i => string.Equals(i.Name, undo.Name, StringComparison.OrdinalIgnoreCase));
            if (live == null)
            {
                ShowStatus($"桌面上找不到「{undo.Name}」，无法回退。");
                _lastDrag = null;
                return;
            }

            AppServices.Desktop.SetPositions([(live.Token, undo.X, undo.Y)]);
            _lastDrag = null;
            AppServices.History.Append($"撤销拖拽：「{undo.Name}」回到 ({undo.X}, {undo.Y})");
            ShowStatus($"已撤销本次拖拽：「{undo.Name}」回到原位置。");
            if (_current != null)
            {
                _ = RenderPreviewAsync(_current);
            }
        }
        catch (Exception ex)
        {
            ShowStatus($"撤销拖拽失败：{ex.Message}");
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (SnapshotsList.SelectedItem is not SnapshotRow row)
        {
            return;
        }

        var result = MessageBox.Show($"确定删除快照「{row.Name}」吗？删除后不可恢复。",
            "确认删除快照", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (result != MessageBoxResult.OK)
        {
            return;
        }

        AppServices.SnapshotStore.Delete(row.Id);
        RefreshList();
    }

    private void ShowStatus(string text, bool isError = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = new SolidColorBrush(
            isError ? Color.FromRgb(200, 60, 60) : Color.FromRgb(16, 124, 16));
    }
}
