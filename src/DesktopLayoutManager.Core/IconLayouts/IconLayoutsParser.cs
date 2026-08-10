using System.Text;
using System.Text.RegularExpressions;
using DesktopLayoutManager.Core.Model;

namespace DesktopLayoutManager.Core.IconLayouts;

/// <summary>解析后的 <c>IconLayouts</c> 内容（见 docs/iconlayouts-format.md）。</summary>
public sealed record IconLayoutsData
{
    public long IconCount { get; init; }

    public IReadOnlyList<IconLayoutRecord> Records { get; init; } = [];

    public Grid? Grid { get; init; }

    public int GridIndex { get; init; }

    public IReadOnlyList<IconCoordinate> Coordinates { get; init; } = [];

    /// <summary>尾部坐标表是否被截断（Explorer 增量写入的进行中值）。</summary>
    public bool IsTruncated { get; init; }

    /// <summary>解析过程中发现的 UTF-16 网格标签（如 "01:(020x009)"，兼容旧样本）。</summary>
    public IReadOnlyList<string> GridLabels { get; init; } = [];
}

/// <summary>图标名称记录。</summary>
public sealed record IconLayoutRecord(int Index, string Name, string Suffix)
{
    public IconKind Kind => Suffix.Contains('\\') ? IconKind.Folder
        : Name.StartsWith("::", StringComparison.Ordinal) ? IconKind.Special
        : IconKind.Item;
}

/// <summary>坐标表条目。X=列号；W=(行号+1) mod 网格行数（行 8 → 0）；Y 实测恒为 0（未知语义）。</summary>
public readonly record struct IconCoordinate(int Index, float X, float Y, float W)
{
    /// <summary>由 W 还原行号：W=0 表示末行（(rows-1)）。</summary>
    public int RowOf(int gridRows)
    {
        return W <= 0 ? Math.Max(gridRows - 1, 0) : (int)Math.Round(W) - 1;
    }
}

/// <summary>
///     <c>IconLayouts</c> 二进制解析器。格式未公开，解析全程防御式：
///     容忍截断、异常长度、未知尾部结构，绝不因单条记录异常而丢弃全部结果。
/// </summary>
public static class IconLayoutsParser
{
    public const int RecordsOffset = 0x20;

    public static IconLayoutsData Parse(byte[] data)
    {
        if (data is null) { throw new ArgumentNullException(nameof(data)); }

        var records = new List<IconLayoutRecord>();
        long iconCount = 0;
        if (data.Length >= 0x20) iconCount = BitConverter.ToInt64(data, 0x18);

        // 记录区：u32 字符数 | u32 0 | UTF-16 名称（字符数-4） | wchar[3] 后缀 | u16 0
        var pos = RecordsOffset;
        var index = 0;
        while (pos + 8 <= data.Length)
        {
            var charCount = BitConverter.ToUInt32(data, pos);
            var zero = BitConverter.ToUInt32(data, pos + 4);
            if (charCount < 4 || charCount > 512 || zero != 0) break; // 记录区结束（或已进入尾部）

            var nameChars = (int)charCount - 4;
            var nameBytes = nameChars * 2;
            if (pos + 8 + nameBytes + 6 > data.Length) break; // 尾部不完整

            string name;
            try
            {
                name = Encoding.Unicode.GetString(data, pos + 8, nameBytes);
            }
            catch (DecoderFallbackException)
            {
                break;
            }

            var suffix = Encoding.Unicode.GetString(data, pos + 8 + nameBytes, 6);
            records.Add(new IconLayoutRecord(index, name, suffix));
            pos += 8 + nameBytes + 6 + 2; // +2 = 末尾 u16 0
            index++;
        }

        // 尾部：网格信息 + 坐标表
        Grid? grid = null;
        var gridIndex = 1;
        var coords = new List<IconCoordinate>();
        var truncated = false;
        var labels = FindGridLabels(data);

        // 网格标签优先（兼容含 "01:(020x009)" 文本的旧样本）
        if (labels.Count > 0 && TryParseLabel(labels[0], out var g)) grid = g;

        if (pos < data.Length)
        {
            var tail = data.AsSpan(pos);
            var gridOffset = -1;
            // 在尾部搜索 u32 列数 + u32 行数 + u32 网格索引 + u32 图标数的四元组
            for (var off = 0; off + 16 <= tail.Length; off += 2)
            {
                var cols = Compat.BitConverterPolyfill.ToInt32(tail.Slice(off, 4));
                var rows = Compat.BitConverterPolyfill.ToInt32(tail.Slice(off + 4, 4));
                var gIdx = Compat.BitConverterPolyfill.ToInt32(tail.Slice(off + 8, 4));
                var count = Compat.BitConverterPolyfill.ToInt32(tail.Slice(off + 12, 4));
                if (cols is > 0 and <= 100 && rows is > 0 and <= 100 && gIdx is >= 0 and <= 9
                    && count > 0 && count <= 10000)
                {
                    grid ??= new Grid(cols, rows);
                    gridIndex = gIdx;
                    gridOffset = off;
                    break;
                }
            }

            // 坐标表：网格元组之后搜索索引顺序递增的 10 字节记录序列。
            // 实测真实样本与写入器的填充字节数不同（12 vs 10），不能假设固定偏移。
            var coordStart = -1;
            var searchFrom = gridOffset >= 0 ? gridOffset + 16 : 0;
            int best = -1, bestLen = 0;
            for (var start = searchFrom; start + 10 <= tail.Length && start < searchFrom + 96; start++)
            {
                var len = SequentialRunLen(tail, start);
                // 并列时取更靠后的起点（避免落在填充零区）
                if (len > bestLen || (len == bestLen && len > 0 && start > best))
                {
                    best = start;
                    bestLen = len;
                }
            }

            if (bestLen >= 1 && Compat.BitConverterPolyfill.ToInt32(tail.Slice(best, 4)) <= iconCount + 1) coordStart = best;

            if (coordStart >= 0)
            {
                var p = coordStart;
                while (p + 10 <= tail.Length)
                {
                    var idx = Compat.BitConverterPolyfill.ToInt32(tail.Slice(p, 4));
                    var x = Bf16ToFloat(Compat.BitConverterPolyfill.ToUInt16(tail.Slice(p + 4, 2)));
                    var y = Bf16ToFloat(Compat.BitConverterPolyfill.ToUInt16(tail.Slice(p + 6, 2)));
                    var w = Bf16ToFloat(Compat.BitConverterPolyfill.ToUInt16(tail.Slice(p + 8, 2)));
                    coords.Add(new IconCoordinate(idx, x, y, w));
                    p += 10;
                }

                if (p < tail.Length) truncated = true; // 尾部残留 → 进行中的写入
            }
        }

        return new IconLayoutsData
        {
            IconCount = iconCount,
            Records = records,
            Grid = grid,
            GridIndex = gridIndex,
            Coordinates = coords,
            IsTruncated = truncated,
            GridLabels = labels
        };
    }

    /// <summary>从指定起点计算 10 字节坐标记录的连续索引序列长度。</summary>
    private static int SequentialRunLen(ReadOnlySpan<byte> tail, int start)
    {
        var len = 0;
        var expected = -1;
        for (var p = start; p + 10 <= tail.Length; p += 10)
        {
            var idx = Compat.BitConverterPolyfill.ToInt32(tail.Slice(p, 4));
            if (idx != expected + 1 && expected >= 0) break;

            expected = idx;
            len++;
        }

        return len;
    }

    /// <summary>扫描 UTF-16 网格标签（如 "01:(020x009)"）。</summary>
    public static List<string> FindGridLabels(byte[] data)
    {
        var result = new List<string>();
        var text = Encoding.Unicode.GetString(data);
        foreach (Match m in
                 Regex.Matches(text, @"\d{2}:\(\d{3}x\d{3}\)"))
            result.Add(m.Value);

        return result;
    }

    private static bool TryParseLabel(string label, out Grid grid)
    {
        grid = new Grid(0, 0);
        var m = Regex.Match(label, @"\(\d{3}x\d{3}\)");
        if (!m.Success) return false;

        var parts = m.Value.Trim('(', ')').Split('x');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var cols) ||
            !int.TryParse(parts[1], out var rows)) return false;

        grid = new Grid(cols, rows);
        return true;
    }

    /// <summary>bfloat16 → float。</summary>
    public static float Bf16ToFloat(ushort value)
    {
        return Compat.BitConverterPolyfill.Int32BitsToSingle(value << 16);
    }

    /// <summary>float → bfloat16（就近舍入）。</summary>
    public static ushort FloatToBf16(float value)
    {
        var bits = Compat.BitConverterPolyfill.SingleToUInt32Bits(value);
        var rounding = 0x7FFF + ((bits >> 16) & 1);
        return (ushort)((bits + rounding) >> 16);
    }
}