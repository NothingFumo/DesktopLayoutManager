using System.Text;
using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.Core.Registry;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.Core.IconLayouts;

/// <summary>字节编辑操作结果。</summary>
public sealed record EditorResult(byte[] Bytes, string Summary);

/// <summary>
/// <c>IconLayouts</c> 字节编辑器：解析 → 结构化修改（改名/移动/坐标/增删/网格）→ 重建二进制。
/// 支持原始十六进制整体编辑（保存前强制校验可解析）。
/// 写回注册表前必须由调用方备份（编辑器内部强制备份）。
/// 注意：该格式未公开且 Explorer 可能忽略或覆盖写回值，属实验性功能。
/// </summary>
public sealed class IconLayoutsEditor
{
    private readonly ShellBagStore _shellBag;
    private readonly BackupService _backup;

    private byte[] _bytes;
    private IconLayoutsData _data;
    private readonly Stack<byte[]> _undoStack = new();
    private const int MaxUndoEntries = 64;

    public IconLayoutsEditor(ShellBagStore shellBag, BackupService backup, byte[] initialBytes)
    {
        _shellBag = shellBag;
        _backup = backup;
        _bytes = initialBytes;
        _data = IconLayoutsParser.Parse(initialBytes);
    }

    public byte[] Bytes => _bytes;

    public IconLayoutsData Data => _data;

    /// <summary>会话撤销栈中可回退的步数。</summary>
    public int UndoCount => _undoStack.Count;

    /// <summary>回退上一步操作（会话内多步撤销）。</summary>
    public EditorResult Undo()
    {
        if (_undoStack.Count == 0)
        {
            throw new InvalidOperationException("没有可撤销的操作。");
        }

        var previous = _undoStack.Pop();
        _bytes = previous;
        _data = IconLayoutsParser.Parse(previous);
        return new EditorResult(previous, "撤销");
    }

    public void ClearUndo() => _undoStack.Clear();

    public static IconLayoutsEditor FromRegistry(ShellBagStore shellBag, BackupService backup)
    {
        var bytes = shellBag.ReadIconLayouts()
            ?? throw new InvalidOperationException("注册表中不存在 IconLayouts 值。");
        return new IconLayoutsEditor(shellBag, backup, bytes);
    }

    /// <summary>重命名记录。</summary>
    public EditorResult RenameRecord(int index, string newName)
    {
        if (index < 0 || index >= _data.Records.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        var records = _data.Records.Select((r, i) => i == index
            ? new IconLayoutRecord(i, newName, r.Suffix)
            : r).ToList();
        var layout = BuildLayout(records, _data.Grid ?? new Grid(0, 0), _data,
            i => CoordinateOf(i, _data, GridRows()));
        var bytes = IconLayoutsWriter.Build(layout, _data.GridIndex);
        return Apply(bytes, $"重命名记录 {index} → {newName}");
    }

    /// <summary>移动记录（改变图标顺序）。</summary>
    public EditorResult MoveRecord(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= _data.Records.Count || toIndex < 0 || toIndex >= _data.Records.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(fromIndex));
        }

        var records = _data.Records.ToList();
        var record = records[fromIndex];
        records.RemoveAt(fromIndex);
        records.Insert(toIndex, record);

        // 重建：名称顺序变化，坐标索引需按新顺序重排
        var layout = BuildLayout(records, _data.Grid ?? new Grid(0, 0), _data);
        var bytes = IconLayoutsWriter.Build(layout, _data.GridIndex);
        return Apply(bytes, $"移动记录 {fromIndex} → {toIndex}");
    }

    /// <summary>设置坐标（列/行）。</summary>
    public EditorResult SetCoordinate(int index, int column, int row)
    {
        if (index < 0 || index >= _data.Records.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        int rows = GridRows();
        var layout = BuildLayout(_data.Records, _data.Grid ?? new Grid(0, 0), _data,
            i => i == index ? (column, row) : CoordinateOf(i, _data, rows));
        var bytes = IconLayoutsWriter.Build(layout, _data.GridIndex);
        return Apply(bytes, $"设置记录 {index} 坐标 → 列 {column} 行 {row}");
    }

    /// <summary>交换两条记录的坐标（Alt+拖拽语义，单步撤销）。</summary>
    public EditorResult SwapCoordinates(int indexA, int indexB)
    {
        if (indexA < 0 || indexA >= _data.Records.Count || indexB < 0 || indexB >= _data.Records.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(indexA));
        }

        if (indexA == indexB)
        {
            throw new ArgumentException("不能与自身交换。", nameof(indexB));
        }

        int rows = GridRows();
        var coordA = CoordinateOf(indexA, _data, rows);
        var coordB = CoordinateOf(indexB, _data, rows);
        var layout = BuildLayout(_data.Records, _data.Grid ?? new Grid(0, 0), _data,
            i =>
            {
                if (i == indexA)
                {
                    return coordB;
                }

                if (i == indexB)
                {
                    return coordA;
                }

                return CoordinateOf(i, _data, rows);
            });
        var bytes = IconLayoutsWriter.Build(layout, _data.GridIndex);
        return Apply(bytes, $"交换记录 {indexA} ↔ {indexB} 坐标");
    }

    /// <summary>新增记录（追加到末尾，坐标默认 0,0）。</summary>
    public EditorResult AddRecord(string name, IconKind kind, int column = 0, int row = 0)
    {
        var records = _data.Records.ToList();
        records.Add(new IconLayoutRecord(records.Count, name,
            kind == IconKind.Folder ? ">\\ " : ">  "));
        var layout = BuildLayout(records, _data.Grid ?? new Grid(0, 0), _data,
            i => i == records.Count - 1 ? (column, row) : CoordinateOf(i, _data, GridRows()));
        var bytes = IconLayoutsWriter.Build(layout, _data.GridIndex);
        return Apply(bytes, $"新增记录 {name}");
    }

    /// <summary>删除记录（坐标表同步收缩）。</summary>
    public EditorResult RemoveRecord(int index)
    {
        if (index < 0 || index >= _data.Records.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        var records = _data.Records.ToList();
        var name = records[index].Name;
        records.RemoveAt(index);
        var layout = BuildLayout(records, _data.Grid ?? new Grid(0, 0), _data,
            i => CoordinateOf(i < index ? i : i + 1, _data, GridRows()));
        var bytes = IconLayoutsWriter.Build(layout, _data.GridIndex);
        return Apply(bytes, $"删除记录 {index} {name}");
    }

    /// <summary>设置网格尺寸。</summary>
    public EditorResult SetGrid(int columns, int rows)
    {
        var layout = BuildLayout(_data.Records, new Grid(columns, rows), _data);
        var bytes = IconLayoutsWriter.Build(layout, _data.GridIndex);
        return Apply(bytes, $"设置网格 → {columns}x{rows}");
    }

    /// <summary>原始十六进制整体编辑（空格忽略）。保存前强制校验可完整解析。</summary>
    public EditorResult EditRaw(string hex)
    {
        var clean = hex.Replace(" ", string.Empty).Replace("\r", string.Empty).Replace("\n", string.Empty);
        if (clean.Length % 2 != 0)
        {
            throw new FormatException("十六进制长度必须为偶数。");
        }

        var bytes = Convert.FromHexString(clean);
        var parsed = IconLayoutsParser.Parse(bytes);
        if (parsed.Records.Count == 0)
        {
            throw new FormatException("编辑后的字节无法解析出任何图标记录，已拒绝写入。");
        }

        return Apply(bytes, $"原始编辑 {_bytes.Length} → {bytes.Length} 字节");
    }

    /// <summary>写回注册表（自动备份原值）。返回备份目录。</summary>
    public string WriteToRegistry()
    {
        string backupDir = _backup.CreateBackup();
        _shellBag.WriteIconLayouts(_bytes);
        return backupDir;
    }

    /// <summary>当前字节的十六进制文本（诊断/原始编辑用）。</summary>
    public string ToHex() => Convert.ToHexString(_bytes);

    private EditorResult Apply(byte[] bytes, string summary)
    {
        if (!bytes.AsSpan().SequenceEqual(_bytes.AsSpan()))
        {
            _undoStack.Push(_bytes);
            if (_undoStack.Count > MaxUndoEntries)
            {
                TrimUndoStack();
            }
        }

        _bytes = bytes;
        _data = IconLayoutsParser.Parse(bytes);
        return new EditorResult(bytes, summary);
    }

    private void TrimUndoStack()
    {
        // Stack 枚举自顶向下（最新优先）：取最新 MaxUndoEntries 条后逆序压回，保持最新在顶
        var keep = _undoStack.Take(MaxUndoEntries).Reverse().ToList();
        _undoStack.Clear();
        foreach (var b in keep)
        {
            _undoStack.Push(b);
        }
    }

    private int GridRows() => Math.Max(_data.Grid?.Rows ?? 0, 1);

    private static Layout BuildLayout(
        IReadOnlyList<IconLayoutRecord> records,
        Grid grid,
        IconLayoutsData data,
        Func<int, (int Col, int Row)>? coordMapper = null)
    {
        int rows = Math.Max(grid.Rows, 1);
        var icons = new List<IconEntry>(records.Count);
        for (int i = 0; i < records.Count; i++)
        {
            var r = records[i];
            (int col, int row) = coordMapper != null
                ? coordMapper(i)
                : CoordinateOf(i, data, rows);
            icons.Add(new IconEntry(r.Name, 0, 0, col, row, r.Kind));
        }

        return new Layout { Grid = grid, Icons = icons };
    }

    /// <summary>按索引取坐标（无坐标记录返回 0,0）。</summary>
    private static (int Col, int Row) CoordinateOf(int index, IconLayoutsData data, int rows)
    {
        foreach (var c in data.Coordinates)
        {
            if (c.Index == index)
            {
                return ((int)Math.Round(c.X), c.RowOf(rows));
            }
        }

        return (0, 0);
    }
}
