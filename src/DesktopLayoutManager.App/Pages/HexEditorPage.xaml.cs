using System.Collections.ObjectModel;
using DesktopLayoutManager.App.Controls;
using DesktopLayoutManager.App.Services;
using DesktopLayoutManager.Core.IconLayouts;
using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI;

namespace DesktopLayoutManager.App.Pages;

public sealed partial class HexEditorPage : Page
{
    private sealed record RecordRow(int Index, string Name, string ColumnText, string RowText, ImageSource? Icon, bool IsDirty, IconKind Kind);

    private readonly IconImageService _icons;
    private readonly ObservableCollection<RecordRow> _rows = [];
    private IconLayoutsEditor? _editor;

    // 变更追踪
    private (string Name, int Col, int Row)[]? _originalRecords;
    private readonly HashSet<int> _dirtyIndices = [];
    private readonly Stack<string> _opKinds = [];

    // hex 分段
    private readonly List<(int RecordIndex, int Start, int Length)> _recordRanges = [];

    public HexEditorPage()
    {
        InitializeComponent();
        _icons = new IconImageService(DispatcherQueue);
        RecordsList.ItemsSource = _rows;
        HexCanvas.IconDropped += OnIconDropped;
        HexCanvas.IconSwapRequested += OnIconSwapRequested;
        HexCanvas.NudgeRequested += OnNudgeRequested;
        HexCanvas.RenameRequested += OnRenameRequested;
        HexCanvas.SelectionChanged += OnCanvasSelectionChanged;
        HexViewer.ByteRangeClicked += OnByteRangeClicked;
        SizeChanged += (_, _) => HexCanvas.FitToView();
        PanelTabs.SelectedIndex = 0;
    }

    // ---------- 载入与渲染 ----------

    private void Load_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _editor = IconLayoutsEditor.FromRegistry(AppServices.ShellBag, AppServices.Backup);
            _editor.ClearUndo();
            _opKinds.Clear();
            _dirtyIndices.Clear();
            _originalRecords = _editor.Data.Records.Select(r => (r.Name, CoordOf(r.Index).Col, CoordOf(r.Index).Row)).ToArray();
            EmptyState.Visibility = Visibility.Collapsed;
            HexBox.Text = _editor.ToHex();
            RefreshAll();
        }
        catch (Exception ex)
        {
            ShowStatus($"载入失败：{ex.Message}", true);
        }
    }

    private (int Col, int Row) CoordOf(int index)
    {
        int rows = Math.Max(_editor?.Data.Grid?.Rows ?? 0, 1);
        foreach (var c in _editor?.Data.Coordinates ?? [])
        {
            if (c.Index == index)
            {
                return ((int)Math.Round(c.X), c.RowOf(rows));
            }
        }

        return (0, 0);
    }

    private async void RefreshAll()
    {
        if (_editor == null)
        {
            return;
        }

        UndoButton.IsEnabled = _editor.UndoCount > 0;
        UndoButton.Content = _editor.UndoCount > 0 ? $"撤销 (Ctrl+Z) ×{_editor.UndoCount}" : "撤销 (Ctrl+Z)";
        InfoText.Text = $"{_editor.Data.Records.Count} 条记录 · 网格 {_editor.Data.Grid?.Label ?? "?"} · 已修改 {_dirtyIndices.Count} 条";
        GridBox.Text = _editor.Data.Grid?.Label.Replace("x", "x") ?? "";
        HexBox.Text = _editor.ToHex();

        // 画布
        HexCanvas.GridColumns = Math.Max(_editor.Data.Grid?.Columns ?? 0, 1);
        HexCanvas.GridRows = Math.Max(_editor.Data.Grid?.Rows ?? 0, 1);
        var items = new List<IconCanvasItem>(_editor.Data.Records.Count);
        foreach (var r in _editor.Data.Records)
        {
            var (col, row) = CoordOf(r.Index);
            var image = await _icons.GetIconAsync(r.Name);
            items.Add(new IconCanvasItem(r.Name, col, row, image, IsDirty: _dirtyIndices.Contains(r.Index)));
        }

        HexCanvas.Rebuild(items);
        HexCanvas.FitToView();

        RefreshRows();
        RefreshHexViewer();
    }

    private void RefreshRows()
    {
        if (_editor == null)
        {
            return;
        }

        string search = SearchBox.Text?.Trim() ?? "";
        var rows = _editor.Data.Records.Select((r, i) => new RecordRow(
            r.Index, r.Name,
            CoordOf(r.Index).Col.ToString(),
            CoordOf(r.Index).Row.ToString(),
            null,
            _dirtyIndices.Contains(r.Index),
            r.Kind)).ToList();

        // 图标缩略图（异步，逐项）
        _ = LoadRowIconsAsync(rows);

        var filtered = rows
            .Where(r => search.Length == 0 || r.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
            .Where(r => FilterAll.IsChecked == true
                || (FilterFolder.IsChecked == true && r.Kind == IconKind.Folder)
                || (FilterSpecial.IsChecked == true && r.Kind == IconKind.Special)
                || (FilterDirty.IsChecked == true && r.IsDirty))
            .ToList();

        _rows.Clear();
        foreach (var r in filtered)
        {
            _rows.Add(r);
        }
    }

    private async Task LoadRowIconsAsync(List<RecordRow> rows)
    {
        foreach (var row in rows)
        {
            if (row.Icon != null)
            {
                continue;
            }

            var icon = await _icons.GetIconAsync(row.Name);
            var idx = _rows.ToList().FindIndex(x => x.Index == row.Index);
            if (idx >= 0)
            {
                var updated = row with { Icon = icon };
                _rows[idx] = updated;
            }
        }
    }

    private void RefreshHexViewer()
    {
        if (_editor == null)
        {
            return;
        }

        // 分段：文件头 / 每条记录 / 尾部（记录结束到末尾）
        var segments = new List<HexSegment>
        {
            new("文件头", 0, IconLayoutsParser.RecordsOffset, Color.FromArgb(255, 128, 128, 128))
        };
        _recordRanges.Clear();
        int pos = IconLayoutsParser.RecordsOffset;
        for (int i = 0; i < _editor.Data.Records.Count; i++)
        {
            var r = _editor.Data.Records[i];
            int size = 2 * (r.Name.Length + 4) + 8;
            _recordRanges.Add((i, pos, size));
            segments.Add(new HexSegment($"记录{i}", pos, size, Color.FromArgb(255, 0, 120, 212)));
            pos += size;
        }

        segments.Add(new HexSegment("尾部", pos, Math.Max(_editor.Bytes.Length - pos, 0), Color.FromArgb(255, 150, 90, 180)));
        HexViewer.SetBytes(_editor.Bytes, segments);
    }

    // ---------- 画布事件 ----------

    private void OnIconDropped(string name, int col, int row) => ApplyCoordinate(name, col, row, "坐标");

    private void OnIconSwapRequested(string name, int col, int row)
    {
        if (_editor == null)
        {
            return;
        }

        try
        {
            int dragged = FindIndexByName(name);
            int target = FindIndexAtCell(col, row);
            if (dragged < 0 || target < 0 || dragged == target)
            {
                return;
            }

            var result = _editor.SwapCoordinates(dragged, target);
            RecordOp("交换", dragged, target);
            AfterOp(result.Summary);
        }
        catch (Exception ex)
        {
            ShowStatus($"交换失败：{ex.Message}", true);
        }
    }

    private void OnNudgeRequested(string name, int dx, int dy)
    {
        if (_editor == null)
        {
            return;
        }

        try
        {
            int index = FindIndexByName(name);
            if (index < 0)
            {
                return;
            }

            var (col, row) = CoordOf(index);
            int newCol = Math.Clamp(col + dx, 0, Math.Max(HexCanvas.GridColumns - 1, 0));
            int newRow = Math.Clamp(row + dy, 0, Math.Max(HexCanvas.GridRows - 1, 0));
            if (newCol == col && newRow == row)
            {
                return;
            }

            var result = _editor.SetCoordinate(index, newCol, newRow);
            RecordOp("坐标", index);
            AfterOp(result.Summary);
        }
        catch (Exception ex)
        {
            ShowStatus($"微调失败：{ex.Message}", true);
        }
    }

    private void OnRenameRequested(string oldName, string newName)
    {
        if (_editor == null)
        {
            return;
        }

        try
        {
            int index = FindIndexByName(oldName);
            if (index < 0)
            {
                return;
            }

            var result = _editor.RenameRecord(index, newName);
            RecordOp("改名", index);
            AfterOp(result.Summary);
        }
        catch (Exception ex)
        {
            ShowStatus($"改名失败：{ex.Message}", true);
        }
    }

    private void OnCanvasSelectionChanged(string? name)
    {
        if (name == null || _editor == null)
        {
            return;
        }

        // 联动：列表滚动到该项 + hex 高亮记录区间
        int index = FindIndexByName(name);
        if (index < 0)
        {
            return;
        }

        var row = _rows.FirstOrDefault(r => r.Index == index);
        if (row != null)
        {
            RecordsList.ScrollIntoView(row);
            RecordsList.SelectedItem = row;
        }

        var range = _recordRanges.FirstOrDefault(r => r.RecordIndex == index);
        if (range != default)
        {
            HexViewer.HighlightRange(range.Start, range.Length);
        }
    }

    private void OnByteRangeClicked(int offset, int length)
    {
        if (_editor == null)
        {
            return;
        }

        var range = _recordRanges.FirstOrDefault(r => offset >= r.Start && offset < r.Start + r.Length);
        if (range == default)
        {
            return;
        }

        var record = _editor.Data.Records[range.RecordIndex];
        HexCanvas.SelectItem(record.Name);
    }

    private int FindIndexByName(string name)
    {
        if (_editor == null)
        {
            return -1;
        }

        for (int i = 0; i < _editor.Data.Records.Count; i++)
        {
            if (_editor.Data.Records[i].Name == name)
            {
                return i;
            }
        }

        return -1;
    }

    private int FindIndexAtCell(int col, int row)
    {
        if (_editor == null)
        {
            return -1;
        }

        for (int i = 0; i < _editor.Data.Records.Count; i++)
        {
            var (c, r) = CoordOf(i);
            if (c == col && r == row)
            {
                return i;
            }
        }

        return -1;
    }

    // ---------- 排序拖拽 ----------

    private void RecordsList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        if (_editor == null || args.Items.FirstOrDefault() is not RecordRow moved)
        {
            return;
        }

        try
        {
            int newIndex = _rows.IndexOf(moved);
            int oldIndex = moved.Index;
            if (oldIndex != newIndex)
            {
                var result = _editor.MoveRecord(oldIndex, newIndex);
                RecordOp("移动", oldIndex, newIndex);
                AfterOp(result.Summary);
            }
        }
        catch (Exception ex)
        {
            ShowStatus($"移动失败：{ex.Message}", true);
            RefreshAll();
        }
    }

    private void RecordsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RecordsList.SelectedItem is RecordRow row && _editor != null && row.Index < _editor.Data.Records.Count)
        {
            HexCanvas.SelectItem(_editor.Data.Records[row.Index].Name);
        }
    }

    // ---------- 变更追踪 ----------

    private void RecordOp(string kind, params int[] indices)
    {
        _opKinds.Push(kind);
        foreach (var i in indices)
        {
            _dirtyIndices.Add(i);
        }
    }

    private void RecomputeDirty()
    {
        if (_editor == null || _originalRecords == null)
        {
            return;
        }

        _dirtyIndices.Clear();
        for (int i = 0; i < _editor.Data.Records.Count && i < _originalRecords.Length; i++)
        {
            var original = _originalRecords[i];
            var current = _editor.Data.Records[i];
            if (current.Name != original.Name || CoordOf(i) != (original.Col, original.Row))
            {
                _dirtyIndices.Add(i);
            }
        }

        // 结构变化（增删）视为全部已修改
        if (_editor.Data.Records.Count != _originalRecords.Length)
        {
            for (int i = 0; i < _editor.Data.Records.Count; i++)
            {
                _dirtyIndices.Add(i);
            }
        }
    }

    // ---------- 撤销 ----------

    private void Page_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        bool ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (ctrl && e.Key == VirtualKey.Z)
        {
            Undo_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (_editor == null || _editor.UndoCount == 0)
        {
            return;
        }

        try
        {
            var result = _editor.Undo();
            if (_opKinds.Count > 0)
            {
                _opKinds.Pop();
            }

            RecomputeDirty();
            AfterOp(result.Summary);
        }
        catch (Exception ex)
        {
            ShowStatus($"撤销失败：{ex.Message}", true);
        }
    }

    // ---------- 按钮操作 ----------

    private int GetIndex()
    {
        if (!int.TryParse(IndexBox.Text, out int index))
        {
            throw new FormatException("索引必须为数字。");
        }

        return index;
    }

    private void ApplyCoordinate(string name, int col, int row, string kind)
    {
        if (_editor == null)
        {
            return;
        }

        try
        {
            int index = FindIndexByName(name);
            if (index < 0)
            {
                return;
            }

            var result = _editor.SetCoordinate(index, col, row);
            RecordOp(kind, index);
            AfterOp(result.Summary);
        }
        catch (Exception ex)
        {
            ShowStatus($"设坐标失败：{ex.Message}", true);
        }
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            RequireEditor();
            int index = GetIndex();
            var result = _editor!.RenameRecord(index, NameBox.Text.Trim());
            RecordOp("改名", index);
            AfterOp(result.Summary);
        }
        catch (Exception ex)
        {
            ShowStatus($"改名失败：{ex.Message}", true);
        }
    }

    private void SetCoord_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            RequireEditor();
            int index = GetIndex();
            var result = _editor!.SetCoordinate(index, int.Parse(ColBox.Text), int.Parse(RowBox.Text));
            RecordOp("坐标", index);
            AfterOp(result.Summary);
        }
        catch (Exception ex)
        {
            ShowStatus($"设坐标失败：{ex.Message}", true);
        }
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            RequireEditor();
            var name = string.IsNullOrWhiteSpace(NameBox.Text) ? $"新图标{DateTime.Now:HHmmss}.lnk" : NameBox.Text.Trim();
            var result = _editor!.AddRecord(name, IconKind.Item,
                int.TryParse(ColBox.Text, out int col) ? col : 0,
                int.TryParse(RowBox.Text, out int row) ? row : 0);
            _dirtyIndices.Add(_editor.Data.Records.Count - 1);
            _opKinds.Push("新增");
            AfterOp(result.Summary);
        }
        catch (Exception ex)
        {
            ShowStatus($"添加失败：{ex.Message}", true);
        }
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            RequireEditor();
            int index = GetIndex();
            var result = _editor!.RemoveRecord(index);
            RecomputeDirty();
            _opKinds.Push("删除");
            AfterOp(result.Summary);
        }
        catch (Exception ex)
        {
            ShowStatus($"删除失败：{ex.Message}", true);
        }
    }

    private void SetGrid_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            RequireEditor();
            var parts = GridBox.Text.Split('x');
            var result = _editor!.SetGrid(int.Parse(parts[0]), int.Parse(parts[1]));
            RecomputeDirty();
            _opKinds.Push("网格");
            AfterOp(result.Summary);
        }
        catch (Exception ex)
        {
            ShowStatus($"设置网格失败：{ex.Message}", true);
        }
    }

    private void EditRaw_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            RequireEditor();
            var result = _editor!.EditRaw(HexBox.Text);
            RecomputeDirty();
            _opKinds.Push("原始编辑");
            AfterOp(result.Summary);
        }
        catch (Exception ex)
        {
            ShowStatus($"原始编辑失败：{ex.Message}", true);
        }
    }

    private async void Write_Click(object sender, RoutedEventArgs e)
    {
        if (_editor == null)
        {
            return;
        }

        // 写回前变更摘要
        var summary = BuildChangeSummary();
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "实验性写入",
            Content = $"变更摘要：{summary}\n\n将把编辑后的字节写回注册表 IconLayouts（自动备份原值）。\n该格式未公开，Explorer 可能忽略或覆盖写回值。继续？",
            PrimaryButtonText = "写回",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        try
        {
            string backupDir = _editor.WriteToRegistry();
            ShowStatus($"已写回 {_editor.Bytes.Length} 字节；备份在 {backupDir}");
            AppServices.History.Append($"字节编辑写回注册表（{_editor.Bytes.Length} 字节）", GuardEventLevel.Success);
        }
        catch (Exception ex)
        {
            ShowStatus($"写回失败：{ex.Message}", true);
        }
    }

    private string BuildChangeSummary()
    {
        var counts = _opKinds.GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count());
        var parts = new List<string>();
        if (counts.TryGetValue("坐标", out int c)) parts.Add($"{c} 条坐标变更");
        if (counts.TryGetValue("交换", out int s)) parts.Add($"{s} 次交换");
        if (counts.TryGetValue("改名", out int r)) parts.Add($"{r} 条改名");
        if (counts.TryGetValue("新增", out int a)) parts.Add($"{a} 条新增");
        if (counts.TryGetValue("删除", out int d)) parts.Add($"{d} 条删除");
        if (counts.TryGetValue("移动", out int m)) parts.Add($"{m} 次排序");
        if (counts.TryGetValue("网格", out int g)) parts.Add($"{g} 次网格调整");
        if (counts.TryGetValue("原始编辑", out int raw)) parts.Add($"{raw} 次原始编辑");
        return parts.Count > 0 ? string.Join("、", parts) : "无变更";
    }

    private void PanelToggle_Click(object sender, RoutedEventArgs e)
    {
        PanelTabs.Visibility = PanelToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshRows();

    private void Filter_Changed(object sender, RoutedEventArgs e) => RefreshRows();

    private void RequireEditor()
    {
        if (_editor == null)
        {
            throw new InvalidOperationException("请先载入 IconLayouts。");
        }
    }

    private void AfterOp(string summary)
    {
        RefreshAll();
        ShowStatus(summary);
    }

    private void ShowStatus(string text, bool isError = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = new SolidColorBrush(
            isError ? Color.FromArgb(255, 200, 60, 60) : Color.FromArgb(255, 16, 124, 16));
    }
}
