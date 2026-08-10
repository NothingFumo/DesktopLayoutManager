using DesktopLayoutManager.Core.Interop;
using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.Tests;

public class V2ServiceTests
{
    [Fact]
    public void 守护历史_追加读取清空()
    {
        var dir = TempDir();
        var store = new GuardHistoryStore(dir);
        store.Append("拓扑变化", GuardEventLevel.Warning);
        store.Append("已恢复", GuardEventLevel.Success);

        var events = store.Load();
        Assert.Equal(2, events.Count);
        Assert.Equal(GuardEventLevel.Success, events[1].Level);
        Assert.Contains("已恢复", events[1].Message);

        store.Clear();
        Assert.Empty(store.Load());
    }

    [Fact]
    public void 守护历史_超限裁剪()
    {
        var dir = TempDir();
        var store = new GuardHistoryStore(dir, 3);
        for (var i = 0; i < 5; i++) store.Append($"事件{i}");

        var events = store.Load();
        Assert.Equal(3, events.Count);
        Assert.Equal("事件2", events[0].Message);
        Assert.Equal("事件4", events[^1].Message);
    }

    [Fact]
    public void 撤销快照_保存读取覆盖()
    {
        var dir = TempDir();
        var undo = new UndoSnapshotStore(dir);
        Assert.False(undo.Exists);

        undo.Save(MakeSnapshot("A"));
        var first = undo.Load();
        Assert.NotNull(first);

        undo.Save(MakeSnapshot("B"));
        var second = undo.Load();
        Assert.NotNull(second);
        Assert.Equal("撤销快照", second!.Name); // 撤销快照统一命名

        undo.Clear();
        Assert.False(undo.Exists);
    }

    [Fact]
    public void 布局几何_由像素推导网格()
    {
        var layout = new Layout
        {
            Grid = new Grid(3, 2),
            Icons =
            [
                new IconEntry("A", 23, 122, 0, 0, IconKind.Item),
                new IconEntry("B", 23, 233, 0, 1, IconKind.Item),
                new IconEntry("C", 118, 122, 1, 0, IconKind.Item),
                new IconEntry("D", 213, 122, 2, 0, IconKind.Item),
                new IconEntry("E", 213, 233, 2, 1, IconKind.Item)
            ]
        };

        var g = LayoutGeometryCalculator.Calculate(layout);
        Assert.Equal(23, g.OriginX, 3);
        Assert.Equal(122, g.OriginY, 3);
        Assert.Equal(95, g.CellWidth, 3);
        Assert.Equal(111, g.CellHeight, 3);

        var rect = g.CellRect(1, 1);
        Assert.Equal(118, rect.X, 3);
        Assert.Equal(233, rect.Y, 3);

        Assert.Equal((2, 1), g.CellAt(g.CellRect(2, 1).X + 5, g.CellRect(2, 1).Y + 5, 3, 2));
        Assert.Null(g.CellAt(9999, 9999, 3, 2));
    }

    private static Snapshot MakeSnapshot(string name)
    {
        return new Snapshot
        {
            Name = name,
            Layout = new Layout { Grid = new Grid(2, 2), Icons = [] }
        };
    }

    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dlm-v2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}

public class RealGeometryTests
{
    [Fact]
    public void 实时几何_由图标像素推导步长()
    {
        var icons = new List<DesktopIcon>
        {
            new(0, "A", 23, 122),
            new(1, "B", 23, 233),
            new(2, "C", 118, 122),
            new(3, "D", 213, 122),
            new(4, "E", 213, 344)
        };

        var g = LayoutGeometryCalculator.FromIcons(icons);
        Assert.Equal(23, g.OriginX, 3);
        Assert.Equal(122, g.OriginY, 3);
        Assert.Equal(95, g.CellWidth, 3);
        Assert.Equal(111, g.CellHeight, 3);
    }

    [Fact]
    public void 实时几何_空列表不崩溃()
    {
        var g = LayoutGeometryCalculator.FromIcons([]);
        Assert.Equal(0, g.OriginX);
        Assert.Equal(1, g.CellWidth);
        Assert.Equal(1, g.CellHeight);
    }
}