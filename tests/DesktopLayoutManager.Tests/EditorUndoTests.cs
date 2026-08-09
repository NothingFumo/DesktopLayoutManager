using DesktopLayoutManager.Core.IconLayouts;
using DesktopLayoutManager.Core.Model;

namespace DesktopLayoutManager.Tests;

public class EditorUndoTests
{
    private static readonly string SamplePath = Path.Combine(AppContext.BaseDirectory, "assets", "IconLayouts.bin");

    private static IconLayoutsEditor NewEditor()
    {
        var bytes = File.ReadAllBytes(SamplePath);
        return new IconLayoutsEditor(null!, null!, bytes);
    }

    [Fact]
    public void 多步操作可逐步撤销()
    {
        var editor = NewEditor();
        editor.RenameRecord(3, "改名一.lnk");
        editor.SetCoordinate(3, 5, 2);
        editor.RenameRecord(0, "改名二");

        Assert.Equal(3, editor.UndoCount);
        Assert.Equal("改名二", editor.Data.Records[0].Name);

        editor.Undo();
        Assert.Equal("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", editor.Data.Records[0].Name);
        Assert.Equal(2, editor.UndoCount);

        editor.Undo();
        Assert.Equal(0, editor.Data.Coordinates.First(c => c.Index == 3).X);

        editor.Undo();
        Assert.Equal("Microsoft Edge.lnk", editor.Data.Records[3].Name);
        Assert.Equal(0, editor.UndoCount);
    }

    [Fact]
    public void 撤销栈_空栈抛出()
    {
        var editor = NewEditor();
        Assert.Throws<InvalidOperationException>(() => editor.Undo());
    }

    [Fact]
    public void 撤销栈_上限裁剪()
    {
        var editor = NewEditor();
        for (int i = 0; i < 70; i++)
        {
            editor.RenameRecord(3, $"名称{i}");
        }

        Assert.Equal(64, editor.UndoCount);

        // 70 次改名（名称0..名称69），栈保留最新 64 步（S68..S5），
        // 撤销 64 次落到 S5 = 名称5
        for (int i = 0; i < 64; i++)
        {
            editor.Undo();
        }

        Assert.Equal("名称5", editor.Data.Records[3].Name);
    }

    [Fact]
    public void 相同字节操作不入栈()
    {
        var editor = NewEditor();
        var before = editor.Bytes;
        editor.EditRaw(Convert.ToHexString(before)); // 无变化

        Assert.Equal(0, editor.UndoCount);
    }

    [Fact]
    public void 撤销后重做路径一致()
    {
        var editor = NewEditor();
        var original = editor.Bytes;
        editor.SetCoordinate(3, 7, 3);
        var moved = editor.Bytes;
        editor.Undo();

        Assert.Equal(original, editor.Bytes);
        Assert.NotEqual(moved, editor.Bytes);

        editor.SetCoordinate(3, 7, 3);
        Assert.Equal(moved, editor.Bytes);
    }
}
