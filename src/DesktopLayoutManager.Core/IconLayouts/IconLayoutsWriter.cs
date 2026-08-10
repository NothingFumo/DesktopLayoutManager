using System.Text;
using DesktopLayoutManager.Core.Model;

namespace DesktopLayoutManager.Core.IconLayouts;

/// <summary>
///     实验性 <c>IconLayouts</c> 写入器。
///     该格式未公开且实测存在 Explorer 增量写入/截断行为，写回注册表可能被 Explorer 丢弃。
///     仅应在明确实验模式下使用，且写入前必须由调用方备份原值（见 <see cref="Services.BackupService" />）。
/// </summary>
public static class IconLayoutsWriter
{
    /// <summary>
    ///     由布局生成二进制。记录顺序 = 图标顺序；坐标 x = 网格列号，y = 0。
    /// </summary>
    public static byte[] Build(Layout layout, int gridIndex = 1)
    {
        var ms = new MemoryStream();

        // 文件头
        ms.Write(new byte[0x10], 0, 0x10); // 16 字节未知区（全零）
        WriteU16(ms, 3);
        WriteU16(ms, 1);
        WriteU16(ms, 1);
        WriteU16(ms, 1);
        WriteI64(ms, layout.Icons.Count);

        // 记录区
        foreach (var icon in layout.Icons)
        {
            var suffix = icon.Kind == IconKind.Folder ? ">\\ " : ">  ";
            var full = icon.Name + suffix;
            var charCount = full.Length + 1; // 名称 + 后缀 3 字符 + 结尾 u16 0
            WriteU32(ms, (uint)charCount);
            WriteU32(ms, 0);
            ms.Write(Encoding.Unicode.GetBytes(full), 0, full.Length * 2);
            WriteU16(ms, 0);
        }

        // 尾部
        WriteI64(ms, 1);
        WriteU16(ms, 2);
        WriteU16(ms, 1);
        ms.Write(new byte[12], 0, 12);
        WriteI64(ms, 1);
        WriteU16(ms, 2);
        WriteU16(ms, 1);
        ms.Write(new byte[12], 0, 12);

        WriteI32(ms, layout.Grid.Columns);
        WriteI32(ms, layout.Grid.Rows);
        WriteI32(ms, gridIndex);
        WriteI32(ms, layout.Icons.Count);
        ms.Write(new byte[10], 0, 10);

        // 坐标表：u32 索引 | bf16 x(列) | bf16 y(恒 0) | bf16 w(行+1 取模网格行数)
        var rows = Math.Max(layout.Grid.Rows, 1);
        for (var i = 0; i < layout.Icons.Count; i++)
        {
            var icon = layout.Icons[i];
            WriteI32(ms, i);
            WriteU16(ms, IconLayoutsParser.FloatToBf16(icon.Column));
            WriteU16(ms, 0);
            WriteU16(ms, IconLayoutsParser.FloatToBf16((icon.Row + 1) % rows));
        }

        return ms.ToArray();
    }

    private static void WriteU16(Stream s, ushort v)
    {
        s.Write(new byte[] { (byte)v, (byte)(v >> 8) }, 0, 2);
    }

    private static void WriteU32(Stream s, uint v)
    {
        s.Write(new byte[] { (byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24) }, 0, 4);
    }

    private static void WriteI32(Stream s, int v)
    {
        WriteU32(s, unchecked((uint)v));
    }

    private static void WriteI64(Stream s, long v)
    {
        for (var i = 0; i < 8; i++) s.WriteByte((byte)(v >> (8 * i)));
    }
}