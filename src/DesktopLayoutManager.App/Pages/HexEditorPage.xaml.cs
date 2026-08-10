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

    // 编辑目标：记录索引 → 目标网格位置（初始 = 桌面实况，应用时按此写桌面 → 0 编辑幂等）
    private readonly Dictionary<int, (int Col, int Row)> _targets = [];

    // 桌面实时实况：名称(归一化) → (PIDL 身份, 像素位置, 网格位置)
    private readonly Dictionary<string, (string Pidl, int X, int Y, int Col, int Row)> _liveIcons = [];

    // 隐藏图标（attrib +h）：文件属性是事实源；画布标记显示，应用布局时跳过
    private readonly HashSet<string> _hiddenKeys = new(StringComparer.OrdinalIgnoreCase);

    public HexEditorPage()
    {
        InitializeComponent();
        _icons = new IconImageService(DispatcherQueue);
        HexCanvas.IconDropped += OnIconDropped;
        HexCanvas.IconSwapRequested += OnIconSwapRequested;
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
            RefreshLiveCells();
            _targets.Clear();
            foreach (var r in _editor.Data.Records)
            {
                // 初始目标 = 桌面实况位置（缺失项用二进制坐标）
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

    /// <summary>刷新桌面实况（PIDL 身份 + 名称→网格位置 + 几何 + 隐藏集合）。</summary>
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
            var geometry = Core.Services.LayoutGeometryCalculator.FromIcons(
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
            HexCanvas.RealGeometry = null; // 桌面不可读回退紧凑网格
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

        // 桌面实时实况（画布参考 + 网格行列）
        RefreshLiveCells();
        Core.Services.LayoutGeometry? realGeometry = HexCanvas.RealGeometry;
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
            bool hidden = missing && _hiddenKeys.Contains(key); // 桌面无此图标且文件被 +h → 隐藏

            // 位置 = 编辑目标（初始 = 桌面实况，拖拽后 = 新目标）→ 0 编辑即桌面现状
            var (placeCol, placeRow) = _targets.TryGetValue(r.Index, out var target)
                ? target
                : (col, row);

            // OutOfSync = 编辑目标与桌面实况不一致（初始目标=桌面 → 载入时即使二进制过期也不误报；
            // 拖拽/编辑后目标偏离桌面 → 紫色提示"已编辑未应用"）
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
        HexCanvas.ZoomFactor = 1.0; // 编辑页默认 1:1，滚动查看，Ctrl+滚轮缩放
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
            if (_targets.TryGetValue(dragged, out var td) && _targets.TryGetValue(target, out var tt))
            {
                _targets[dragged] = tt;
                _targets[target] = td;
            }

            RecordOp("交换", dragged, target);
            AfterOp(result.Summary);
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

            _targets[index] = (col, row);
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

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            RequireEditor();
            var name = string.IsNullOrWhiteSpace(NameBox.Text) ? $"新图标{DateTime.Now:HHmmss}.lnk" : NameBox.Text.Trim();
            var result = _editor!.AddRecord(name, IconKind.Item,
                int.TryParse(ColBox.Text, out int col) ? col : 0,
                int.TryParse(RowBox.Text, out int row) ? row : 0);
            _targets[_editor.Data.Records.Count - 1] = (col, row);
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
            _targets.Remove(index);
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
            Title = "存档到注册表",
            Content = $"变更摘要：{summary}\n\n将编辑后的字节写入注册表 IconLayouts（自动备份原值）。\n注意：仅作存档，Explorer 重启后可能覆盖，桌面更新请用「应用到桌面」。继续？",
            PrimaryButtonText = "存档",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        try
        {
            // 存档 = 当前编辑状态：先把目标位置同步进二进制
            foreach (var kv in _targets)
            {
                if (kv.Key < _editor.Data.Records.Count)
                {
                    var (col, row) = CoordOf(kv.Key);
                    if (col != kv.Value.Col || row != kv.Value.Row)
                    {
                        _editor.SetCoordinate(kv.Key, kv.Value.Col, kv.Value.Row);
                    }
                }
            }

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

    private void Fit_Click(object sender, RoutedEventArgs e)
    {
        HexCanvas.FitToView();
    }

    /// <summary>把编辑结果应用到桌面：按名称（归一化）匹配，像素 = 桌面几何映射。</summary>
    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_editor == null)
        {
            return;
        }

        try
        {
            // 应用前保存撤销现场
            AppServices.Undo.Save(AppServices.Capture.Capture("撤销快照"));
            UndoApplyButton.IsEnabled = true;

            // PIDL 方案：按 shell 身份定位（对改名/显示名变化免疫），0 编辑目标=当前 → 幂等
            var view = new Core.Interop.ShellFolderView();
            var geometry = Core.Services.LayoutGeometryCalculator.FromIcons(
                _liveIcons.Values.Select(i => new Core.Interop.DesktopIcon(0, "", i.X, i.Y)).ToList());
            var targets = new List<(string Pidl, int X, int Y)>();
            int missing = 0;
            int hiddenSkipped = 0;
            foreach (var r in _editor.Data.Records)
            {
                string key = NameNormalizer.Normalize(r.Name);
                if (_hiddenKeys.Contains(key))
                {
                    hiddenSkipped++; // 隐藏图标不参与应用（IFolderView 中不存在）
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
            RefreshAll(); // 重读桌面，一致数刷新
        }
        catch (Exception ex)
        {
            ShowStatus($"应用失败：{ex.Message}", true);
        }
    }

    /// <summary>撤销上次应用（恢复应用前的桌面现场）。</summary>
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
