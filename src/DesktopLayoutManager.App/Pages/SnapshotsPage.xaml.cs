using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace DesktopLayoutManager.App.Pages;

public sealed partial class SnapshotsPage : Page
{
    private sealed record SnapshotRow(string Id, string Name, string Detail);

    private Snapshot? _current;
    private LayoutGeometry? _geometry;
    private IReadOnlyList<Core.Interop.DesktopIcon>? _liveIcons;
    private Rectangle? _dragGhost;
    private int _draggedIndex = -1;

    public SnapshotsPage()
    {
        InitializeComponent();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        RefreshList();
    }

    private void RefreshList()
    {
        SnapshotsList.ItemsSource = AppServices.SnapshotStore.List().Select(s => new SnapshotRow(
            s.Id,
            s.Name,
            $"{s.Layout.Icons.Count} 个图标 · 网格 {s.Layout.Grid.Label} · {s.CreatedAt:yyyy-MM-dd HH:mm}")).ToList();
    }

    private void SnapshotsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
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
        RenderPreview(snapshot);
    }

    // ---------- 布局预览渲染 ----------

    private void RenderPreview(Snapshot snapshot)
    {
        PreviewCanvas.Children.Clear();
        _dragGhost = null;
        _draggedIndex = -1;

        _geometry = LayoutGeometryCalculator.Calculate(snapshot.Layout);
        _liveIcons = AppServices.ListView.ReadIcons();
        var liveNames = _liveIcons.Select(i => i.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        int cols = Math.Max(snapshot.Layout.Grid.Columns, 1);
        int rows = Math.Max(snapshot.Layout.Grid.Rows, 1);

        // 网格底格
        for (int c = 0; c < cols; c++)
        {
            for (int r = 0; r < rows; r++)
            {
                var cell = _geometry.CellRect(c, r);
                var rect = new Rectangle
                {
                    Width = cell.Width - 4,
                    Height = cell.Height - 4,
                    Stroke = new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)),
                    StrokeThickness = 1,
                    RadiusX = 4,
                    RadiusY = 4
                };
                Canvas.SetLeft(rect, cell.X + 2);
                Canvas.SetTop(rect, cell.Y + 2);
                PreviewCanvas.Children.Add(rect);
            }
        }

        // 图标块（缺失图标红色标注）
        int index = 0;
        foreach (var icon in snapshot.Layout.Icons)
        {
            var rect = _geometry.CellRect(icon.Column, icon.Row);
            bool missing = !liveNames.Contains(icon.Name);
            var block = new Border
            {
                Width = rect.Width - 8,
                Height = rect.Height - 8,
                Background = new SolidColorBrush(missing ? Color.FromArgb(60, 200, 60, 60) : Color.FromArgb(40, 0, 120, 212)),
                BorderBrush = new SolidColorBrush(missing ? Color.FromArgb(220, 200, 60, 60) : Color.FromArgb(160, 0, 120, 212)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Tag = icon.Name
            };
            var text = new TextBlock
            {
                Text = icon.Name,
                FontSize = 11,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(4, 2, 4, 2)
            };
            block.Child = text;
            block.PointerPressed += Block_PointerPressed;
            block.PointerMoved += Block_PointerMoved;
            block.PointerReleased += Block_PointerReleased;
            block.PointerCanceled += Block_PointerCanceled;
            block.PointerCaptureLost += Block_PointerCaptureLost;
            Canvas.SetLeft(block, rect.X + 4);
            Canvas.SetTop(block, rect.Y + 4);
            PreviewCanvas.Children.Add(block);
            index++;
        }

        // 预览图例
        var legend = new TextBlock
        {
            Text = $"快照「{snapshot.Name}」· {snapshot.Layout.Icons.Count} 个图标 · 网格 {cols}x{rows} · 拖拽图标可调整位置",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromArgb(180, 96, 96, 96)),
            IsHitTestVisible = false
        };
        Canvas.SetLeft(legend, 8);
        Canvas.SetTop(legend, 8);
        PreviewCanvas.Children.Add(legend);
    }

    // ---------- 拖拽编辑 ----------

    private void Block_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Border block || _geometry == null)
        {
            return;
        }

        var point = e.GetCurrentPoint(PreviewCanvas).Position;
        var cell = _geometry.CellAt(point.X, point.Y,
            Math.Max(_current?.Layout.Grid.Columns ?? 1, 1),
            Math.Max(_current?.Layout.Grid.Rows ?? 1, 1));
        if (cell == null)
        {
            return;
        }

        // 找到该格子里的图标（按快照）
        _draggedIndex = FindSnapshotIndex(cell.Value.Col, cell.Value.Row);
        if (_draggedIndex < 0)
        {
            return;
        }

        var ghost = new Rectangle
        {
            Width = block.ActualWidth,
            Height = block.ActualHeight,
            Fill = new SolidColorBrush(Color.FromArgb(80, 0, 120, 212)),
            RadiusX = 6,
            RadiusY = 6,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(ghost, point.X - block.ActualWidth / 2);
        Canvas.SetTop(ghost, point.Y - block.ActualHeight / 2);
        PreviewCanvas.Children.Add(ghost);
        _dragGhost = ghost;

        block.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void Block_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_dragGhost == null || _geometry == null)
        {
            return;
        }

        var point = e.GetCurrentPoint(PreviewCanvas).Position;
        Canvas.SetLeft(_dragGhost, point.X - _dragGhost.Width / 2);
        Canvas.SetTop(_dragGhost, point.Y - _dragGhost.Height / 2);
    }

    private void Block_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_dragGhost == null || _geometry == null || _current == null || _draggedIndex < 0)
        {
            return;
        }

        var point = e.GetCurrentPoint(PreviewCanvas).Position;
        var cell = _geometry.CellAt(point.X, point.Y,
            Math.Max(_current.Layout.Grid.Columns, 1),
            Math.Max(_current.Layout.Grid.Rows, 1));
        if (cell != null && _current.Layout.Icons[_draggedIndex] is { } icon)
        {
            // 实时生效：按名称找到桌面图标并设置像素位置
            var targetRect = _geometry.CellRect(cell.Value.Col, cell.Value.Row);
            var liveIcon = _liveIcons?.FirstOrDefault(i =>
                string.Equals(i.Name, icon.Name, StringComparison.OrdinalIgnoreCase));
            if (liveIcon != null)
            {
                AppServices.ListView.SetPosition(liveIcon.Index, (int)targetRect.X, (int)targetRect.Y);
                AppServices.History.Append($"拖拽调整「{icon.Name}」→ 列 {cell.Value.Col} 行 {cell.Value.Row}");
            }
        }

        FinishDrag(sender);
        RenderPreview(_current); // 从实机重读，反映拖拽结果
    }

    private void Block_PointerCanceled(object sender, PointerRoutedEventArgs e) => FinishDrag(sender);
    private void Block_PointerCaptureLost(object sender, PointerRoutedEventArgs e) => FinishDrag(sender);

    private void FinishDrag(object sender)
    {
        if (sender is Border block && _dragGhost != null)
        {
            PreviewCanvas.Children.Remove(_dragGhost);
            block.ReleasePointerCaptures();
        }

        _dragGhost = null;
        _draggedIndex = -1;
    }

    private int FindSnapshotIndex(int col, int row)
    {
        if (_current == null)
        {
            return -1;
        }

        for (int i = 0; i < _current.Layout.Icons.Count; i++)
        {
            if (_current.Layout.Icons[i].Column == col && _current.Layout.Icons[i].Row == row)
            {
                return i;
            }
        }

        return -1;
    }

    // ---------- 操作 ----------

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

    private void RestoreFlyout_Click(object sender, RoutedEventArgs e) => RestoreSnapshot(SelectedSnapshot());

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
            RenderPreview(snapshot);
        }
        catch (Exception ex)
        {
            AppServices.History.Append($"恢复失败：{ex.Message}", GuardEventLevel.Error);
        }
    }

    private void Export_Click(object sender, RoutedEventArgs e) => ExportSnapshot(SelectedSnapshot());

    private void ExportFlyout_Click(object sender, RoutedEventArgs e) => ExportSnapshot(SelectedSnapshot());

    private void ExportSnapshot(Snapshot? snapshot)
    {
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

    private void RevertDrag_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null)
        {
            return;
        }

        try
        {
            var result = AppServices.Restore.Restore(_current.Layout);
            AppServices.History.Append($"撤销拖拽：已复位 {result.RestoredCount} 个图标");
            RenderPreview(_current);
        }
        catch (Exception ex)
        {
            AppServices.History.Append($"撤销拖拽失败：{ex.Message}", GuardEventLevel.Error);
        }
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (SnapshotsList.SelectedItem is not SnapshotRow row)
        {
            return;
        }

        AppServices.SnapshotStore.Delete(row.Id);
        RefreshList();
    }
}
