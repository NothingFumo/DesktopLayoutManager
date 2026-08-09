using DesktopLayoutManager.Core.IconLayouts;
using DesktopLayoutManager.Core.Model;

namespace DesktopLayoutManager.Tests;

public class IconLayoutsEditorTests
{
    private static readonly string SamplePath = Path.Combine(AppContext.BaseDirectory, "assets", "IconLayouts.bin");

    private static IconLayoutsEditor NewEditor()
    {
        var bytes = File.ReadAllBytes(SamplePath);
        return new IconLayoutsEditor(null!, null!, bytes);
    }

    [Fact]
    public void 重命名记录_名称更新且记录数不变()
    {
        var editor = NewEditor();
        var result = editor.RenameRecord(3, "MyApp.lnk");

        Assert.Equal(90, editor.Data.Records.Count);
        Assert.Equal("MyApp.lnk", editor.Data.Records[3].Name);
        Assert.True(result.Summary.Contains("MyApp.lnk"));
    }

    [Fact]
    public void 设置坐标_列行写入并回读()
    {
        var editor = NewEditor();
        editor.SetCoordinate(3, 7, 2);

        var coord = editor.Data.Coordinates.FirstOrDefault(c => c.Index == 3);
        Assert.Equal(7.0f, coord.X);
        Assert.Equal(3.0f, coord.W); // 行 2 → w=3
    }

    [Fact]
    public void 删除记录_坐标表同步收缩()
    {
        var editor = NewEditor();
        editor.RemoveRecord(0);

        Assert.Equal(89, editor.Data.Records.Count);
        Assert.Equal("::{645FF040-5081-101B-9F08-00AA002F954E}", editor.Data.Records[0].Name);
        // 原索引 1 的坐标现在属于索引 0
        Assert.Equal(0, editor.Data.Coordinates[0].Index);
    }

    [Fact]
    public void 新增记录_追加末尾()
    {
        var editor = NewEditor();
        editor.AddRecord("新图标.lnk", IconKind.Item, 5, 1);

        Assert.Equal(91, editor.Data.Records.Count);
        Assert.Equal("新图标.lnk", editor.Data.Records[^1].Name);
        var coord = editor.Data.Coordinates.FirstOrDefault(c => c.Index == 90);
        Assert.Equal(5.0f, coord.X);
        Assert.Equal(2.0f, coord.W);
    }

    [Fact]
    public void 移动记录_顺序变化且可解析()
    {
        var editor = NewEditor();
        editor.MoveRecord(3, 0);

        Assert.Equal(90, editor.Data.Records.Count);
        Assert.Equal("Microsoft Edge.lnk", editor.Data.Records[0].Name);
        Assert.True(editor.Data.Coordinates.Count >= 89);
    }

    [Fact]
    public void 原始十六进制编辑_合法输入生效_非法拒绝()
    {
        var editor = NewEditor();
        string hex = editor.ToHex();

        var result = editor.EditRaw(hex);
        Assert.Equal(90, editor.Data.Records.Count);

        // 非法十六进制字符应拒绝
        Assert.Throws<FormatException>(() => editor.EditRaw("ZZ00"));
        // 奇数长度应拒绝
        Assert.Throws<FormatException>(() => editor.EditRaw("ABC"));
    }

    [Fact]
    public void 设置网格_元组更新()
    {
        var editor = NewEditor();
        editor.SetGrid(24, 10);

        Assert.Equal(24, editor.Data.Grid!.Columns);
        Assert.Equal(10, editor.Data.Grid.Rows);
    }
}
