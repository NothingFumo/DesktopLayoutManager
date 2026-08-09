using DesktopLayoutManager.Core.IconLayouts;
using DesktopLayoutManager.Core.Model;

namespace DesktopLayoutManager.Tests;

public class IconLayoutsParserTests
{
    private static readonly string SamplePath = Path.Combine(AppContext.BaseDirectory, "assets", "IconLayouts.bin");

    [Fact]
    public void 解析真实样本_记录数与头部计数一致()
    {
        var data = File.ReadAllBytes(SamplePath);
        var parsed = IconLayoutsParser.Parse(data);

        Assert.Equal(90, parsed.IconCount);
        Assert.Equal(90, parsed.Records.Count);
    }

    [Fact]
    public void 解析真实样本_网格与坐标表正确()
    {
        var data = File.ReadAllBytes(SamplePath);
        var parsed = IconLayoutsParser.Parse(data);

        Assert.NotNull(parsed.Grid);
        Assert.Equal(20, parsed.Grid!.Columns);
        Assert.Equal(9, parsed.Grid.Rows);
        Assert.Equal(1, parsed.GridIndex);
        Assert.Equal(89, parsed.Coordinates.Count);
        Assert.True(parsed.IsTruncated);
    }

    [Fact]
    public void 解析真实样本_名称与索引顺序一致()
    {
        var data = File.ReadAllBytes(SamplePath);
        var parsed = IconLayoutsParser.Parse(data);

        Assert.Equal("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", parsed.Records[0].Name);
        Assert.Equal("::{645FF040-5081-101B-9F08-00AA002F954E}", parsed.Records[1].Name);
        Assert.Equal("Microsoft Edge.lnk", parsed.Records[3].Name);
        Assert.True(parsed.Records.All(r => r.Name.Length > 0));
    }

    [Fact]
    public void 解析真实样本_目录后缀识别为Folder()
    {
        var data = File.ReadAllBytes(SamplePath);
        var parsed = IconLayoutsParser.Parse(data);

        var folder = parsed.Records.First(r => r.Name == "新建文件夹");
        Assert.Equal(IconKind.Folder, folder.Kind);
        var special = parsed.Records[0];
        Assert.Equal(IconKind.Special, special.Kind);
        var link = parsed.Records[3];
        Assert.Equal(IconKind.Item, link.Kind);
    }

    [Fact]
    public void 写入器往返_记录与坐标完整保留()
    {
        var layout = new Layout
        {
            Grid = new Grid(20, 9),
            Icons =
            [
                new IconEntry("此电脑", 0, 0, 0, 0, IconKind.Special),
                new IconEntry("新建文件夹", 23, 122, 0, 1, IconKind.Folder),
                new IconEntry("Steam.lnk", 118, 122, 1, 0, IconKind.Item),
                new IconEntry("腾讯QQ.lnk", 118, 233, 1, 1, IconKind.Item)
            ]
        };

        var bytes = IconLayoutsWriter.Build(layout);
        var parsed = IconLayoutsParser.Parse(bytes);

        Assert.False(parsed.IsTruncated);
        Assert.Equal(4, parsed.Records.Count);
        Assert.Equal("此电脑", parsed.Records[0].Name);
        Assert.Equal(IconKind.Folder, parsed.Records[1].Kind);
        Assert.Equal(20, parsed.Grid!.Columns);
        Assert.Equal(9, parsed.Grid.Rows);
        Assert.Equal(4, parsed.Coordinates.Count);
        Assert.Equal(0, parsed.Coordinates[0].Index);
        Assert.Equal(0.0f, parsed.Coordinates[1].X); // 新建文件夹 列 0
        Assert.Equal(1.0f, parsed.Coordinates[2].X); // Steam 列 1
        // w = (行号+1) mod 网格行数
        Assert.Equal(1.0f, parsed.Coordinates[0].W); // 此电脑 row0 → 1
        Assert.Equal(2.0f, parsed.Coordinates[1].W); // 新建文件夹 row1 → 2
        Assert.Equal(1.0f, parsed.Coordinates[2].W); // Steam row0 → 1
    }

    [Fact]
    public void 解析器容忍截断的坐标表()
    {
        var layout = new Layout
        {
            Grid = new Grid(20, 9),
            Icons = Enumerable.Range(0, 10)
                .Select(i => new IconEntry($"Icon{i}.lnk", i * 95, 122, i, 0, IconKind.Item))
                .ToList()
        };

        var bytes = IconLayoutsWriter.Build(layout);
        var truncated = bytes[..^3]; // 截掉最后一条坐标的部分字节
        var parsed = IconLayoutsParser.Parse(truncated);

        Assert.Equal(10, parsed.Records.Count); // 记录区不受影响
        Assert.True(parsed.IsTruncated);
    }

    [Fact]
    public void 解析真实样本_坐标行字段与实机一致()
    {
        var data = File.ReadAllBytes(SamplePath);
        var parsed = IconLayoutsParser.Parse(data);

        // 此电脑 (idx0): 列 0 行 0 → w=1; 回收站 (idx1): 列 0 行 1 → w=2
        Assert.Equal(0.0f, parsed.Coordinates[0].X);
        Assert.Equal(1.0f, parsed.Coordinates[0].W);
        Assert.Equal(2.0f, parsed.Coordinates[1].W);
        // Excel (idx8) 为每列末行 → w=0（(8+1) mod 9 = 0）
        Assert.Equal(1.0f, parsed.Coordinates[8].X);
        Assert.Equal(0.0f, parsed.Coordinates[8].W);
    }

    [Fact]
    public void 解析空数据不崩溃()
    {
        var parsed = IconLayoutsParser.Parse([]);
        Assert.Empty(parsed.Records);
        Assert.Empty(parsed.Coordinates);
        Assert.False(parsed.IsTruncated);
    }

    [Fact]
    public void bf16转换往返精度()
    {
        foreach (float v in new[] { 0f, 1f, 2f, 3f, 9f, 18f, 0.5f, 1234f })
        {
            ushort b = IconLayoutsParser.FloatToBf16(v);
            float back = IconLayoutsParser.Bf16ToFloat(b);
            Assert.True(Math.Abs(back - v) <= Math.Max(1f, Math.Abs(v) * 0.01f), $"{v} -> {back}");
        }
    }

    [Fact]
    public void 解析含网格标签文本的旧样本()
    {
        // 构造：记录区 + UTF-16 标签（兼容文档 5034 字节样本的标签形态）
        var layout = new Layout
        {
            Grid = new Grid(20, 9),
            Icons = [new IconEntry("A.lnk", 0, 0, 0, 0, IconKind.Item)]
        };
        var bytes = IconLayoutsWriter.Build(layout);
        var withLabel = bytes.Concat(System.Text.Encoding.Unicode.GetBytes("01:(020x009)")).ToArray();

        var parsed = IconLayoutsParser.Parse(withLabel);
        Assert.Contains("01:(020x009)", parsed.GridLabels);
        Assert.Equal(20, parsed.Grid!.Columns);
        Assert.Equal(9, parsed.Grid.Rows);
    }
}
