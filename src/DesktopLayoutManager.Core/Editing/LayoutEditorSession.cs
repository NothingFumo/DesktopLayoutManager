using DesktopLayoutManager.Core.IconLayouts;
using DesktopLayoutManager.Core.Interop;
using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.Core.Registry;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.Core.Editing;

/// <summary>隐藏图标集合的 seam：生产读 <c>attrib +h</c> 文件属性，测试注入内存集合。</summary>
public interface IHiddenIcons
{
    /// <summary>隐藏图标的归一化名称集合。</summary>
    IReadOnlyCollection<string> ReadNormalized();
}

/// <summary><see cref="IHiddenIcons" /> 的生产 adapter：文件属性是显隐的唯一事实源（ADR-0001）。</summary>
public sealed class DesktopHiddenIcons : IHiddenIcons
{
    private readonly IconVisibilityService _visibility;

    public DesktopHiddenIcons(IconVisibilityService? visibility = null)
    {
        _visibility = visibility ?? new IconVisibilityService();
    }

    public IReadOnlyCollection<string> ReadNormalized()
    {
        return _visibility.Scan()
            .Where(i => i.IsHidden)
            .Select(i => NameNormalizer.Normalize(i.Name))
            .ToList();
    }
}

/// <summary>画布单元：放置格 + 缺失/隐藏/已修改/未应用标记。</summary>
public sealed record EditorCell(
    string Name,
    string Key,
    int Column,
    int Row,
    bool Missing,
    bool Hidden,
    bool Dirty,
    bool OutOfSync);

/// <summary>应用到桌面的结果。</summary>
public sealed record EditorApplyReport(int Applied, int Missing, int HiddenSkipped);

/// <summary>
///     布局编辑会话：记录表 + 桌面实况 + 编辑目标 + 变更追踪 + 撤销栈 + 应用到桌面。
///     UI 只负责渲染 <see cref="Cells" /> 与转发事件；相同语义在 WinUI/WPF 两版页面各写一份会漂移。
/// </summary>
public sealed class LayoutEditorSession
{
    private readonly IDesktopIcons _desktop;
    private readonly IconLayoutsEditor _editor;
    private readonly IHiddenIcons _hidden;
    private readonly HashSet<string> _hiddenKeys = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>桌面实况：归一化名 → (句柄, 像素, 网格)。</summary>
    private readonly Dictionary<string, (string Token, int X, int Y, int Col, int Row)> _liveIcons = [];
    private readonly Stack<string> _opKinds = [];
    private readonly HashSet<int> _dirtyIndices = [];
    private (string Name, int Col, int Row)[] _originalRecords = [];

    /// <summary>编辑目标：记录索引 → 目标网格位置（初始 = 桌面实况，应用时按此写桌面）。</summary>
    private readonly Dictionary<int, (int Col, int Row)> _targets = [];

    /// <summary>每步字节操作前的目标快照：撤销时一并回退，避免画布留下已撤销的拖拽。</summary>
    private readonly Stack<Dictionary<int, (int Col, int Row)>> _targetSnapshots = [];

    public LayoutEditorSession(IconLayoutsEditor editor, IDesktopIcons desktop, IHiddenIcons hidden)
    {
        _editor = editor;
        _desktop = desktop;
        _hidden = hidden;
        _editor.ClearUndo();
        _originalRecords = editor.Data.Records
            .Select(r => (r.Name, CoordOf(r.Index).Col, CoordOf(r.Index).Row))
            .ToArray();
        RefreshLive();
        ResetTargets();
    }

    /// <summary>载入注册表 IconLayouts 并建立会话。</summary>
    public static LayoutEditorSession FromRegistry(ShellBagStore shellBag, BackupService backup,
        IDesktopIcons desktop, IHiddenIcons hidden)
    {
        return new LayoutEditorSession(IconLayoutsEditor.FromRegistry(shellBag, backup), desktop, hidden);
    }

    public int RecordCount => _editor.Data.Records.Count;

    public int UndoCount => _editor.UndoCount;

    public int DirtyCount => _dirtyIndices.Count;

    public string Hex => _editor.ToHex();

    public string GridLabel => _editor.Data.Grid?.Label ?? "";

    public byte[] Bytes => _editor.Bytes;

    /// <summary>桌面实况几何；桌面不可读时为 null（回退紧凑网格）。</summary>
    public LayoutGeometry? Geometry { get; private set; }

    public int GridColumns { get; private set; }

    public int GridRows { get; private set; }

    public IReadOnlyList<EditorCell> Cells { get; private set; } = [];

    /// <summary>与桌面一致的记录数（目标位置 = 桌面实况）。</summary>
    public int SyncCount { get; private set; }

    /// <summary>当前目标位置（记录索引 → 网格格），应用时使用。</summary>
    public IReadOnlyDictionary<int, (int Col, int Row)> Targets => _targets;

    // ---------- 操作 ----------

    public EditorResult Move(string name, int col, int row)
    {
        var index = RequireIndex(name);
        return Execute(() => _editor.SetCoordinate(index, col, row),
            () => _targets[index] = (col, row), "坐标", index);
    }

    public EditorResult Swap(string name, int col, int row)
    {
        var dragged = RequireIndex(name);
        var target = IndexAtCell(col, row);
        if (dragged < 0 || target < 0) throw new InvalidOperationException("拖动目标格没有可交换的记录。");
        if (dragged == target) throw new InvalidOperationException("不能与自身交换。");

        return Execute(() =>
            {
                var result = _editor.SwapCoordinates(dragged, target);
                if (_targets.TryGetValue(dragged, out var td) && _targets.TryGetValue(target, out var tt))
                {
                    _targets[dragged] = tt;
                    _targets[target] = td;
                }

                return result;
            }, null, "交换", dragged, target);
    }

    public EditorResult Rename(string oldName, string newName)
    {
        return RenameAt(RequireIndex(oldName), newName);
    }

    public EditorResult RenameAt(int index, string newName)
    {
        return Execute(() => _editor.RenameRecord(index, newName), null, "改名", index);
    }

    /// <summary>新增记录（追加到末尾），返回新索引。</summary>
    public EditorResult Add(string name, int col, int row, out int newIndex)
    {
        var index = -1;
        var result = Execute(() =>
            {
                var r = _editor.AddRecord(name, IconKind.Item, col, row);
                index = _editor.Data.Records.Count - 1;
                _targets[index] = (col, row);
                _dirtyIndices.Add(index);
                return r;
            }, null, "新增");
        newIndex = index;
        return result;
    }

    public EditorResult Remove(int index)
    {
        return Execute(() =>
            {
                var result = _editor.RemoveRecord(index);
                _targets.Remove(index);
                RecomputeDirty();
                return result;
            }, null, "删除");
    }

    public EditorResult SetGrid(int columns, int rows)
    {
        return Execute(() =>
            {
                var result = _editor.SetGrid(columns, rows);
                RecomputeDirty();
                return result;
            }, null, "网格");
    }

    public EditorResult EditRaw(string hex)
    {
        return Execute(() =>
            {
                var result = _editor.EditRaw(hex);
                RecomputeDirty();
                return result;
            }, null, "原始编辑");
    }

    public EditorResult Undo()
    {
        var result = _editor.Undo();
        if (_opKinds.Count > 0) _opKinds.Pop();
        if (_targetSnapshots.Count > 0)
        {
            var snapshot = _targetSnapshots.Pop();
            _targets.Clear();
            foreach (var kv in snapshot) _targets[kv.Key] = kv.Value;
        }

        RecomputeDirty();
        return AfterOp(result);
    }

    /// <summary>把编辑目标写进二进制（存档到注册表前调用，使字节与画布一致）。</summary>
    public void SyncTargetsToBytes()
    {
        foreach (var kv in _targets)
        {
            if (kv.Key >= _editor.Data.Records.Count) continue;

            var (col, row) = CoordOf(kv.Key);
            if (col != kv.Value.Col || row != kv.Value.Row)
                _editor.SetCoordinate(kv.Key, kv.Value.Col, kv.Value.Row);
        }
    }

    /// <summary>写回注册表（内部强制备份），返回备份目录。</summary>
    public string WriteToRegistry()
    {
        return _editor.WriteToRegistry();
    }

    /// <summary>应用到桌面：按句柄批量写像素；0 编辑时目标 = 桌面实况 → 幂等。</summary>
    public EditorApplyReport Apply()
    {
        RefreshLive(); // 应用到桌面之前重读：桌面位置与隐藏集合可能已变化
        var targets = new List<(string Token, int X, int Y)>();
        var missing = 0;
        var hiddenSkipped = 0;
        foreach (var r in _editor.Data.Records)
        {
            var key = NameNormalizer.Normalize(r.Name);
            if (_hiddenKeys.Contains(key))
            {
                hiddenSkipped++;
                continue;
            }

            if (Geometry == null || !_liveIcons.TryGetValue(key, out var live))
            {
                missing++;
                continue;
            }

            var (col, row) = _targets.TryGetValue(r.Index, out var target) ? target : CoordOf(r.Index);
            var px = Geometry.CellRect(col, row);
            targets.Add((live.Token, (int)px.X, (int)px.Y));
        }

        var applied = targets.Count == 0 ? 0 : _desktop.SetPositions(targets);
        RefreshLive(); // 应用后重读桌面，一致数刷新
        return new EditorApplyReport(applied, missing, hiddenSkipped);
    }

    public string ChangeSummary()
    {
        var counts = _opKinds.GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count());
        var parts = new List<string>();
        void Add(string kind, string format)
        {
            if (counts.TryGetValue(kind, out var n)) parts.Add(string.Format(format, n));
        }

        Add("坐标", "{0} 条坐标变更");
        Add("交换", "{0} 次交换");
        Add("改名", "{0} 条改名");
        Add("新增", "{0} 条新增");
        Add("删除", "{0} 条删除");
        Add("网格", "{0} 次网格调整");
        Add("原始编辑", "{0} 次原始编辑");
        return parts.Count > 0 ? string.Join("、", parts) : "无变更";
    }

    /// <summary>信息栏文本（两种 UI 共用同一措辞）。</summary>
    public string InfoText(int loadedIconCount)
    {
        if (Geometry != null)
            return $"{RecordCount} 条记录 · 桌面几何 {Geometry.CellWidth:0}x{Geometry.CellHeight:0}px · " +
                   $"桌面网格 {GridColumns}x{GridRows} · 一致 {SyncCount} 条 · 图标 {loadedIconCount}/{RecordCount} · " +
                   $"已修改 {DirtyCount} 条";

        return $"{RecordCount} 条记录 · 网格 {(string.IsNullOrEmpty(GridLabel) ? "?" : GridLabel)} · " +
               $"已修改 {DirtyCount} 条（桌面不可读）";
    }

    /// <summary>目标格 → 记录索引（拖拽交换用）。</summary>
    public int IndexAtCell(int col, int row)
    {
        for (var i = 0; i < RecordCount; i++)
        {
            var (c, r) = CoordOf(i);
            if (c == col && r == row) return i;
        }

        return -1;
    }

    // ---------- 内部 ----------

    public (int Col, int Row) CoordOf(int index)
    {
        var rows = Math.Max(_editor.Data.Grid?.Rows ?? 0, 1);
        foreach (var c in _editor.Data.Coordinates)
            if (c.Index == index)
                return ((int)Math.Round(c.X), c.RowOf(rows));

        return (0, 0);
    }

    private int RequireIndex(string name)
    {
        for (var i = 0; i < RecordCount; i++)
            if (_editor.Data.Records[i].Name == name)
                return i;

        throw new InvalidOperationException($"画布上不存在「{name}」。");
    }

    /// <summary>重置目标 = 桌面实况（缺失项用二进制坐标）。</summary>
    private void ResetTargets()
    {
        _targets.Clear();
        foreach (var r in _editor.Data.Records)
        {
            var key = NameNormalizer.Normalize(r.Name);
            _targets[r.Index] = _liveIcons.TryGetValue(key, out var live)
                ? (live.Col, live.Row)
                : CoordOf(r.Index);
        }

        RebuildCells();
    }

    /// <summary>重读桌面实况（句柄 + 网格位置 + 几何 + 隐藏集合）。</summary>
    private void RefreshLive()
    {
        _liveIcons.Clear();
        _hiddenKeys.Clear();
        try
        {
            foreach (var key in _hidden.ReadNormalized()) _hiddenKeys.Add(key);

            var live = _desktop.ReadIcons();
            Geometry = LayoutGeometryCalculator.FromHandles(live);
            foreach (var icon in live)
            {
                var cell = Geometry.CellAt(icon.X, icon.Y, 200, 200);
                if (cell != null)
                    _liveIcons[NameNormalizer.Normalize(icon.Name)] =
                        (icon.Token, icon.X, icon.Y, cell.Value.Col, cell.Value.Row);
            }
        }
        catch
        {
            Geometry = null; // 桌面不可读 → 页面回退紧凑网格
        }

        RebuildCells();
    }

    private void RebuildCells()
    {
        var cells = new List<EditorCell>(RecordCount);
        var sync = 0;
        foreach (var r in _editor.Data.Records)
        {
            var (col, row) = CoordOf(r.Index);
            var key = NameNormalizer.Normalize(r.Name);
            var missing = Geometry != null && !_liveIcons.ContainsKey(key);
            var hidden = missing && _hiddenKeys.Contains(key);
            var (placeCol, placeRow) = _targets.TryGetValue(r.Index, out var target) ? target : (col, row);
            var outOfSync = !missing && _liveIcons.TryGetValue(key, out var liveCell)
                                     && (placeCol != liveCell.Col || placeRow != liveCell.Row);
            if (!missing && !outOfSync) sync++;

            cells.Add(new EditorCell(r.Name, key, placeCol, placeRow, missing, hidden,
                _dirtyIndices.Contains(r.Index), outOfSync));
        }

        Cells = cells;
        SyncCount = sync;
        GridColumns = Geometry != null
            ? _liveIcons.Values.Select(c => c.Col).DefaultIfEmpty(0).Max() + 1
            : Math.Max(_editor.Data.Grid?.Columns ?? 0, 1);
        GridRows = Geometry != null
            ? _liveIcons.Values.Select(c => c.Row).DefaultIfEmpty(0).Max() + 1
            : Math.Max(_editor.Data.Grid?.Rows ?? 0, 1);
    }

    private void RecordOp(string kind, params int[] indices)
    {
        _opKinds.Push(kind);
        foreach (var i in indices) _dirtyIndices.Add(i);
    }

    private void RecomputeDirty()
    {
        _dirtyIndices.Clear();
        for (var i = 0; i < RecordCount && i < _originalRecords.Length; i++)
        {
            var original = _originalRecords[i];
            var current = _editor.Data.Records[i];
            if (current.Name != original.Name || CoordOf(i) != (original.Col, original.Row))
                _dirtyIndices.Add(i);
        }

        if (RecordCount != _originalRecords.Length)
            for (var i = 0; i < RecordCount; i++)
                _dirtyIndices.Add(i);
    }

    /// <summary>执行一步操作：字节变更成功才记录目标快照（撤销时成对回退）。</summary>
    private EditorResult Execute(Func<EditorResult> op, Action? mutateTargets, string kind, params int[] indices)
    {
        var targetsBefore = new Dictionary<int, (int Col, int Row)>(_targets);
        var undoBefore = _editor.UndoCount;
        var result = op();
        mutateTargets?.Invoke();
        if (_editor.UndoCount > undoBefore) _targetSnapshots.Push(targetsBefore);
        RecordOp(kind, indices);
        return AfterOp(result);
    }

    private EditorResult AfterOp(EditorResult result)
    {
        RebuildCells();
        return result;
    }
}
