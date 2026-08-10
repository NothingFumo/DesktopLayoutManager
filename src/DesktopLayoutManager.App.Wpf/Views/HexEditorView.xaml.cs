using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DesktopLayoutManager.App.Wpf.Controls;
using DesktopLayoutManager.App.Wpf.Services;
using DesktopLayoutManager.Core.IconLayouts;
using DesktopLayoutManager.Core.Services;
using DesktopLayoutManager.Core.Model;

namespace DesktopLayoutManager.App.Wpf.Views;

/// <summary>布局编辑页（WPF 版）：载入 IconLayouts → 画布所见即所得 → 应用到桌面。</summary>
public partial class HexEditorView : UserControl
{
    private readonly IconImageService _icons;
    private IconLayoutsEditor? _editor;

    private (string Name, int Col, int Row)[]? _originalRecords;
    private readonly HashSet<int> _dirtyIndices = [];
    private readonly Stack<string> _opKinds = [];
    private readonly Dictionary<int, (int Col, int Row)> _targets = [];
    private readonly Dictionary<string, (string Pidl, int X, int Y, int Col, int Row)> _liveIcons = [];
    private readonly HashSet<string> _hiddenKeys = new(StringComparer.OrdinalIgnoreCase);

    public HexEditorView()
    {
        InitializeComponent();
        _icons = new IconImageService(Dispatcher);
        HexCanvas.IconDropped += OnIconDropped;
        HexCanvas.IconSwapRequested += OnIconSwapRequested;
        HexCanvas.RenameRequested += OnRenameRequested;
        Loaded += (_, _) => HexCanvas.FitToView();
    }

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
            RefreshLiveCells();
            _targets.Clear();
            foreach (var r in _editor.Data.Records)
            {
                string k = NameNormalizer.Normalize(r.Name);
                _targets[r.Index] = _liveIcons.TryGetValue(k, out var lc)
                    ? (lc.Col, lc.Row)
                    : CoordOf(r.Index);
            }

            EmptyState.Visibility = Visibility.Collapsed;
            HexBox.Text = _editor.ToHex();
            ApplyButton.IsEnabled = true;
            UndoApplyButton.IsEnabled = AppServices.Undo.Exists;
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

    private void RefreshLiveCells()
    {
        _liveIcons.Clear();
        try
        {
            _hiddenKeys.Clear();
            foreach (var item in AppServices.Visibility.Scan().Where(i => i.IsHidden))
            {
                _hiddenKeys.Add(NameNormalizer.Normalize(item.Name));
            }

            var live = new Core.Interop.ShellFolderView().ReadIcons();
            var geometry = LayoutGeometryCalculator.FromIcons(
                live.Select(i => new Core.Interop.DesktopIcon(0, i.Name, i.X, i.Y)).ToList());
            foreach (var icon in live)
            {
                var cell = geometry.CellAt(icon.X, icon.Y, 200, 200);
                if (cell != null)
                {
                    _liveIcons[NameNormalizer.Normalize(icon.Name)] =
                        (icon.PidlBase64, icon.X, icon.Y, cell.Value.Col, cell.Value.Row);
                }
            }

            HexCanvas.RealGeometry = geometry;
        }
        catch
        {
            HexCanvas.RealGeometry = null;
        }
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

        RefreshLiveCells();
        LayoutGeometry? realGeometry = HexCanvas.RealGeometry;
        if (_liveIcons.Count == 0)
        {
            realGeometry = null;
        }

        HexCanvas.RealGeometry = realGeometry;
        int syncCount = 0;
        var items = new List<IconCanvasItem>(_editor.Data.Records.Count);
        foreach (var r in _editor.Data.Records)
        {
            var (col, row) = CoordOf(r.Index);
            var image = await _icons.GetIconAsync(r.Name);
            string key = NameNormalizer.Normalize(r.Name);
            bool missing = realGeometry != null && !_liveIcons.ContainsKey(key);
            bool hidden = missing && _hiddenKeys.Contains(key);

            var (placeCol, placeRow) = _targets.TryGetValue(r.Index, out var target)
                ? target
                : (col, row);

            bool outOfSync = !missing && _liveIcons.TryGetValue(key, out var liveCell)
                             && (placeCol != liveCell.Col || placeRow != liveCell.Row);
            if (!missing && !outOfSync)
            {
                syncCount++;
            }

            items.Add(new IconCanvasItem(r.Name, placeCol, placeRow, image,
                IsMissing: missing && !hidden, IsDirty: _dirtyIndices.Contains(r.Index),
                OutOfSync: outOfSync, IsHidden: hidden,
                DisplayName: NameNormalizer.Normalize(r.Name)));
        }

        int gridCols = realGeometry != null
            ? (_liveIcons.Values.Select(c => c.Col).DefaultIfEmpty(0).Max() + 1)
            : Math.Max(_editor.Data.Grid?.Columns ?? 0, 1);
        int gridRows = realGeometry != null
            ? (_liveIcons.Values.Select(c => c.Row).DefaultIfEmpty(0).Max() + 1)
            : Math.Max(_editor.Data.Grid?.Rows ?? 0, 1);
        HexCanvas.GridColumns = gridCols;
        HexCanvas.GridRows = gridRows;

        int loadedIcons = items.Count(i => i.Icon != null);
        InfoText.Text = realGeometry != null
            ? $"{_editor.Data.Records.Count} 条记录 · 桌面几何 {realGeometry.CellWidth:0}x{realGeometry.CellHeight:0}px · 桌面网格 {HexCanvas.GridColumns}x{HexCanvas.GridRows} · 一致 {syncCount} 条 · 图标 {loadedIcons}/{items.Count} · 已修改 {_dirtyIndices.Count} 条"
            : $"{_editor.Data.Records.Count} 条记录 · 网格 {_editor.Data.Grid?.Label ?? "?"} · 已修改 {_dirtyIndices.Count} 条（桌面不可读）";

        HexCanvas.Rebuild(items);
        HexCanvas.ZoomFactor = 1.0;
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
            var targetRecord = _editor.Data.Records
                .FirstOrDefault(r => CoordOf(r.Index).Col == col && CoordOf(r.Index).Row == row);
            if (targetRecord == null)
            {
                return;
            }

            var result = _editor.SwapCoordinates(dragged, targetRecord.Index);
            if (_targets.TryGetValue(dragged, out var td) && _targets.TryGetValue(targetRecord.Index, out var tt))
            {
                _targets[dragged] = tt;
                _targets[targetRecord.Index] = td;
            }

            RecordOp("交换", dragged, targetRecord.Index);
        }
        catch (Exception ex)
        {
            ShowStatus($"交换失败：{ex.Message}", true);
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
            var result = _editor.RenameRecord(index, newName);
            _dirtyIndices.Add(index);
            RecordOp("改名", index);
        }
        catch (Exception ex)
        {
            ShowStatus($"改名失败：{ex.Message}", true);
        }
    }

    private int FindIndexByName(string name)
    {
        foreach (var r in _editor?.Data.Records ?? [])
        {
            if (string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return r.Index;
            }
        }

        throw new InvalidOperationException($"未找到记录：{name}");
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
            _targets[index] = (col, row);
            var result = _editor.SetCoordinate(index, col, row);
            _dirtyIndices.Add(index);
            RecordOp(kind, index);
        }
        catch (Exception ex)
        {
            ShowStatus($"操作失败：{ex.Message}", true);
        }
    }

    private void RecordOp(string kind, int index)
    {
        _opKinds.Push(kind);
        AfterOp($"{kind} 记录 {index}");
    }

    private void RecordOp(string kind, int a, int b)
    {
        _opKinds.Push(kind);
        AfterOp($"{kind} 记录 {a} ↔ {b}");
    }

    private void AfterOp(string summary)
    {
        RefreshAll();
        ShowStatus(summary);
    }

    // ---------- 行内编辑 ----------

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (_editor == null || !int.TryParse(IndexBox.Text, out int index))
        {
            return;
        }

        try
        {
            var result = _editor.RenameRecord(index, NameBox.Text);
            _dirtyIndices.Add(index);
            RecordOp("改名", index);
        }
        catch (Exception ex)
        {
            ShowStatus($"改名失败：{ex.Message}", true);
        }
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (_editor == null || string.IsNullOrWhiteSpace(NameBox.Text))
        {
            return;
        }

        try
        {
            int.TryParse(ColBox.Text, out int col);
            int.TryParse(RowBox.Text, out int row);
            var result = _editor.AddRecord(NameBox.Text, IconKind.Item, col, row);
            _targets[_editor.Data.Records.Count - 1] = (col, row);
            _dirtyIndices.Add(_editor.Data.Records.Count - 1);
            _opKinds.Push("新增");
            AfterOp($"新增 {NameBox.Text}");
        }
        catch (Exception ex)
        {
            ShowStatus($"添加失败：{ex.Message}", true);
        }
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (_editor == null || !int.TryParse(IndexBox.Text, out int index))
        {
            return;
        }

        try
        {
            var result = _editor.RemoveRecord(index);
            _targets.Remove(index);
            RecomputeDirty();
            _opKinds.Push("删除");
            AfterOp($"删除记录 {index}");
        }
        catch (Exception ex)
        {
            ShowStatus($"删除失败：{ex.Message}", true);
        }
    }

    private void RecomputeDirty()
    {
        var originals = _originalRecords ?? [];
        _dirtyIndices.Clear();
        for (int i = 0; i < Math.Min(originals.Length, _editor?.Data.Records.Count ?? 0); i++)
        {
            var cur = _editor!.Data.Records[i];
            var (n, c, r) = originals[i];
            if (cur.Name != n || CoordOf(i).Col != c || CoordOf(i).Row != r)
            {
                _dirtyIndices.Add(i);
            }
        }
    }

    private void SetGrid_Click(object sender, RoutedEventArgs e)
    {
        if (_editor == null)
        {
            return;
        }

        var parts = GridBox.Text.Split('x');
        if (parts.Length != 2 || !int.TryParse(parts[0], out int cols) || !int.TryParse(parts[1], out int rows))
        {
            ShowStatus("网格格式应为 列x行", true);
            return;
        }

        try
        {
            _editor.SetGrid(cols, rows);
            _opKinds.Push("网格");
            AfterOp($"网格 → {cols}x{rows}");
        }
        catch (Exception ex)
        {
            ShowStatus($"网格设置失败：{ex.Message}", true);
        }
    }

    // ---------- 应用 / 撤销 ----------

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_editor == null)
        {
            return;
        }

        try
        {
            AppServices.Undo.Save(AppServices.Capture.Capture("撤销快照"));
            UndoApplyButton.IsEnabled = true;

            var view = new Core.Interop.ShellFolderView();
            var geometry = LayoutGeometryCalculator.FromIcons(
                _liveIcons.Values.Select(i => new Core.Interop.DesktopIcon(0, "", i.X, i.Y)).ToList());
            var targets = new List<(string Pidl, int X, int Y)>();
            int missing = 0;
            int hiddenSkipped = 0;
            foreach (var r in _editor.Data.Records)
            {
                string key = NameNormalizer.Normalize(r.Name);
                if (_hiddenKeys.Contains(key))
                {
                    hiddenSkipped++;
                    continue;
                }

                var (col, row) = _targets.TryGetValue(r.Index, out var target)
                    ? target
                    : CoordOf(r.Index);
                var px = geometry.CellRect(col, row);
                if (_liveIcons.TryGetValue(key, out var live))
                {
                    targets.Add((live.Pidl, (int)px.X, (int)px.Y));
                }
                else
                {
                    missing++;
                }
            }

            int applied = view.SetPositions(targets);
            AppServices.History.Append($"布局编辑应用：{applied} 个图标到位，{missing} 个缺失，{hiddenSkipped} 个隐藏跳过");
            ShowStatus($"已应用 {applied} 个图标到桌面（缺失 {missing}，隐藏 {hiddenSkipped} 个跳过）");
            RefreshAll();
        }
        catch (Exception ex)
        {
            ShowStatus($"应用失败：{ex.Message}", true);
        }
    }

    private void UndoApply_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var undo = AppServices.Undo.Load();
            if (undo == null)
            {
                return;
            }

            var result = AppServices.Restore.Restore(undo.Layout);
            AppServices.Undo.Clear();
            UndoApplyButton.IsEnabled = false;
            AppServices.History.Append($"已撤销上次应用：{result.RestoredCount} 个图标复位");
            ShowStatus($"已撤销应用（复位 {result.RestoredCount} 个图标）");
            RefreshAll();
        }
        catch (Exception ex)
        {
            ShowStatus($"撤销应用失败：{ex.Message}", true);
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
            _editor.Undo();
            if (_opKinds.Count > 0)
            {
                _opKinds.Pop();
            }

            RecomputeDirty();
            AfterOp("撤销");
        }
        catch (Exception ex)
        {
            ShowStatus($"撤销失败：{ex.Message}", true);
        }
    }

    // ---------- 高级 ----------

    private void EditRaw_Click(object sender, RoutedEventArgs e)
    {
        if (_editor == null)
        {
            return;
        }

        try
        {
            var result = _editor.EditRaw(HexBox.Text);
            RecomputeDirty();
            _opKinds.Push("原始编辑");
            AfterOp($"原始编辑 {result.Bytes.Length} 字节");
        }
        catch (Exception ex)
        {
            ShowStatus($"原始编辑失败：{ex.Message}", true);
        }
    }

    private void Write_Click(object sender, RoutedEventArgs e)
    {
        if (_editor == null)
        {
            return;
        }

        try
        {
            string backupDir = _editor.WriteToRegistry();
            AppServices.History.Append($"已存档到注册表（备份：{backupDir}）", GuardEventLevel.Success);
            ShowStatus($"已存档到注册表（备份：{backupDir}）");
        }
        catch (Exception ex)
        {
            ShowStatus($"存档失败：{ex.Message}", true);
        }
    }

    /// <summary>Ctrl+Z 撤销快捷键 + 方向键微调（与 WinUI 版一致）。</summary>
    private void View_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Z && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            Undo_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void Fit_Click(object sender, RoutedEventArgs e) => HexCanvas.FitToView();

    private void ShowStatus(string text, bool isError = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = new SolidColorBrush(
            isError ? Color.FromRgb(200, 60, 60) : Color.FromRgb(16, 124, 16));
    }
}
