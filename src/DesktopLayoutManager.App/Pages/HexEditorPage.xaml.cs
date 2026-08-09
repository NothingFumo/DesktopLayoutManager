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

/// <summary>
/// 字节编辑页（画布全屏）：载入 IconLayouts → 画布即桌面。
/// 拖拽移动（Alt+交换）、双击改名、方向键微调、行内所有操作实时写字节，Ctrl+Z 会话撤销。
/// </summary>
public sealed partial class HexEditorPage : Page
{
    private readonly IconImageService _icons;
    private IconLayoutsEditor? _editor;

    // 变更追踪
    private (string Name, int Col, int Row)[]? _originalRecords;
    private readonly HashSet<int> _dirtyIndices = [];
    private readonly Stack<string> _opKinds = [];

    public HexEditorPage()
    {
        InitializeComponent();
        _icons = new IconImageService(DispatcherQueue);
        HexCanvas.IconDropped += OnIconDropped;
        HexCanvas.IconSwapRequested += OnIconSwapRequested;
        HexCanvas.NudgeRequested += OnNudgeRequested;
        HexCanvas.RenameRequested += OnRenameRequested;
        SizeChanged += (_, _) => HexCanvas.FitToView();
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
            _originalRecords = _editor.Data.Records
                .Select(r => (r.Name, CoordOf(r.Index).Col, CoordOf(r.Index).Row)).ToArray();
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
        GridBox.Text = _editor.Data.Grid?.Label.Replace("x", "x") ?? "";
        HexBox.Text = _editor.ToHex();

        HexCanvas.GridColumns = Math.Max(_editor.Data.Grid?.Columns ?? 0, 1);
        HexCanvas.GridRows = Math.Max(_editor.Data.Grid?.Rows ?? 0, 1);

        // 与桌面一致：画布 = 桌面实况（图标按实时像素位置渲染），
        // 二进制旧坐标与桌面不一致的条目用 OutOfSync 紫色标记
        Core.Services.LayoutGeometry? realGeometry = null;
        Dictionary<string, (int Col, int Row)> liveCells = [];
        try
        {
            var live = AppServices.ListView.ReadIcons();
            realGeometry = Core.Services.LayoutGeometryCalculator.FromIcons(live);
            foreach (var icon in live)
            {
                var cell = realGeometry.CellAt(icon.X, icon.Y, 200, 200);
                if (cell != null)
                {
                    liveCells[icon.Name] = cell.Value;
                }
            }
        }
        catch
        {
            // 读不到桌面时回退紧凑网格
        }

        HexCanvas.RealGeometry = realGeometry;
        int syncCount = 0;
        var items = new List<IconCanvasItem>(_editor.Data.Records.Count);
        foreach (var r in _editor.Data.Records)
        {
            var (col, row) = CoordOf(r.Index);
            var image = await _icons.GetIconAsync(r.Name);
            bool missing = realGeometry != null && !liveCells.ContainsKey(r.Name);
            bool outOfSync = !missing && liveCells.TryGetValue(r.Name, out var liveCell)
                             && (liveCell.Col != col || liveCell.Row != row);
            if (!missing && !outOfSync)
            {
                syncCount++;
            }

            // 位置 = 桌面实况；二进制旧坐标不一致时紫色标记
            var (placeCol, placeRow) = missing ? (col, row) : liveCells[r.Name];
            items.Add(new IconCanvasItem(r.Name, placeCol, placeRow, image,
                IsMissing: missing, IsDirty: _dirtyIndices.Contains(r.Index), OutOfSync: outOfSync));
        }

        int gridCols = realGeometry != null
            ? (liveCells.Values.Select(c => c.Col).DefaultIfEmpty(0).Max() + 1)
            : Math.Max(_editor.Data.Grid?.Columns ?? 0, 1);
        int gridRows = realGeometry != null
            ? (liveCells.Values.Select(c => c.Row).DefaultIfEmpty(0).Max() + 1)
            : Math.Max(_editor.Data.Grid?.Rows ?? 0, 1);
        HexCanvas.GridColumns = gridCols;
        HexCanvas.GridRows = gridRows;

        InfoText.Text = realGeometry != null
            ? $"{_editor.Data.Records.Count} 条记录 · 桌面几何 {realGeometry.CellWidth:0}x{realGeometry.CellHeight:0}px · 与桌面一致 {syncCount} 条 · 已修改 {_dirtyIndices.Count} 条"
            : $"{_editor.Data.Records.Count} 条记录 · 网格 {_editor.Data.Grid?.Label ?? "?"} · 已修改 {_dirtyIndices.Count} 条（桌面不可读）";

        HexCanvas.Rebuild(items);
        HexCanvas.FitToView();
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
        if (counts.TryGetValue("网格", out int g)) parts.Add($"{g} 次网格调整");
        if (counts.TryGetValue("原始编辑", out int raw)) parts.Add($"{raw} 次原始编辑");
        return parts.Count > 0 ? string.Join("、", parts) : "无变更";
    }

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
