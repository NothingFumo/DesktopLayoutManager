using DesktopLayoutManager.Core.Editing;
using DesktopLayoutManager.Core.IconLayouts;
using DesktopLayoutManager.Core.Interop;
using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.Tests;

/// <summary>布局编辑会话：目标/一致/未应用/隐藏/撤销/应用语义（无 UI）。</summary>
public class LayoutEditorSessionTests
{
    private static readonly byte[] Fixture = IconLayoutsWriter.Build(new Layout
    {
        Grid = new Grid(4, 3),
        Icons =
        [
            new IconEntry("A.lnk", 0, 0, 0, 0, IconKind.Item),
            new IconEntry("B.lnk", 0, 0, 1, 1, IconKind.Item),
            new IconEntry("H.lnk", 0, 0, 2, 0, IconKind.Item)
        ]
    });

    private static (LayoutEditorSession Session, InMemoryDesktopIcons Desktop, InMemoryHiddenIcons Hidden) NewSession()
    {
        var desktop = new InMemoryDesktopIcons();
        desktop.Icons.Add(new DesktopIconHandle("tok-a", "A.lnk", 0, 0));
        desktop.Icons.Add(new DesktopIconHandle("tok-b", "B.lnk", 95, 111));

        var hidden = new InMemoryHiddenIcons();
        var session = new LayoutEditorSession(new IconLayoutsEditor(null!, null!, Fixture), desktop, hidden);
        return (session, desktop, hidden);
    }

    [Fact]
    public void 载入_目标等于桌面实况_缺失计入Missing()
    {
        var (session, _, _) = NewSession();

        Assert.Equal(3, session.RecordCount);
        Assert.Equal(2, session.SyncCount);
        Assert.Equal(0, session.DirtyCount);
        Assert.Equal([0, 0], new[] { session.Cells[0].Column, session.Cells[0].Row });
        Assert.False(session.Cells[0].OutOfSync);
        Assert.True(session.Cells[2].Missing);
        var rect = session.Geometry!.CellRect(1, 1);
        Assert.Equal((95.0, 111.0), (rect.X, rect.Y));
    }

    [Fact]
    public void 零编辑应用_写入位置等于桌面实况()
    {
        var (session, desktop, _) = NewSession();

        var report = session.Apply();

        Assert.Equal(2, report.Applied);
        Assert.Equal(1, report.Missing);
        Assert.Equal(0, report.HiddenSkipped);
        Assert.Equal([("tok-a", 0, 0), ("tok-b", 95, 111)], desktop.Writes.ToArray());
    }

    [Fact]
    public void 拖拽改格_标记未应用并写出新像素()
    {
        var (session, desktop, _) = NewSession();

        session.Move("A.lnk", 2, 2);

        var cell = session.Cells[0];
        Assert.Equal((2, 2), (cell.Column, cell.Row));
        Assert.True(cell.OutOfSync);
        Assert.True(cell.Dirty);
        Assert.Contains("坐标变更", session.ChangeSummary());

        session.Apply();
        Assert.Equal(("tok-a", 190, 222), desktop.Writes[0]);
    }

    [Fact]
    public void 隐藏图标_应用时跳过()
    {
        var (session, desktop, hidden) = NewSession();
        hidden.Keys.Add(NameNormalizer.Normalize("H.lnk"));
        session.Move("A.lnk", 0, 0); // 触发重建

        var report = session.Apply();

        Assert.Equal(1, report.HiddenSkipped);
        Assert.DoesNotContain(desktop.Writes, w => w.Token == "tok-h");
        Assert.True(session.Cells[2].Hidden);
    }

    [Fact]
    public void 撤销_回到载入状态并清空修改标记()
    {
        var (session, _, _) = NewSession();
        session.Move("B.lnk", 3, 2);
        Assert.Equal(1, session.DirtyCount);
        Assert.Equal(1, session.UndoCount);

        session.Undo();

        Assert.Equal(0, session.DirtyCount);
        Assert.Equal(0, session.UndoCount);
        Assert.Equal((1, 1), (session.Cells[1].Column, session.Cells[1].Row));
    }

    [Fact]
    public void 新增记录_进入画布并计入摘要()
    {
        var (session, _, _) = NewSession();

        var result = session.Add("New.lnk", 3, 2, out var index);

        Assert.Equal(4, session.RecordCount);
        Assert.Equal(3, index);
        Assert.Equal((3, 2), (session.Cells[index].Column, session.Cells[index].Row));
        Assert.Contains("新增", session.ChangeSummary());
        Assert.Contains("New.lnk", result.Summary);
    }

    [Fact]
    public void 改名后_原名称不再可定位()
    {
        var (session, _, _) = NewSession();
        session.Rename("A.lnk", "A2.lnk");

        Assert.Equal("A2.lnk", session.Cells[0].Name);
        Assert.Throws<InvalidOperationException>(() => session.Move("A.lnk", 1, 1));
    }

    private sealed class InMemoryDesktopIcons : IDesktopIcons
    {
        public List<(string Token, int X, int Y)> Writes { get; } = [];
        public List<DesktopIconHandle> Icons { get; } = [];

        public IReadOnlyList<DesktopIconHandle> ReadIcons()
        {
            return Icons.ToList();
        }

        public int SetPositions(IReadOnlyList<(string Token, int X, int Y)> targets)
        {
            Writes.Clear();
            Writes.AddRange(targets);
            return targets.Count;
        }
    }

    private sealed class InMemoryHiddenIcons : IHiddenIcons
    {
        public HashSet<string> Keys { get; } = new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyCollection<string> ReadNormalized()
        {
            return Keys;
        }
    }
}
