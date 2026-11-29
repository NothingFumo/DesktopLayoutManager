using DesktopLayoutManager.Core.Interop;
using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.Tests;

/// <summary>恢复计划的纯逻辑：顺序分配、钳制启发式、漂移比较——不碰桌面、不等待。</summary>
public class RestorePlannerTests
{
    private static Layout Layout(params (string Name, int X, int Y)[] icons)
    {
        return new Layout
        {
            Grid = new Grid(19, 9),
            Icons = icons
                .Select((i, idx) => new IconEntry(i.Name, i.X, i.Y, idx, 0, IconKind.Item))
                .ToList()
        };
    }

    private static List<DesktopIconHandle> Live(params (string Token, string Name, int X, int Y)[] icons)
    {
        return icons.Select(i => new DesktopIconHandle(i.Token, i.Name, i.X, i.Y)).ToList();
    }

    [Fact]
    public void 同名图标_按Y后X顺序分配给实况图标()
    {
        // 目标：A 在下方（Y=400）先入队？不——按 Y 升序，所以 Y=100 的目标先被消费
        var layout = Layout(("A.lnk", 0, 400), ("A.lnk", 0, 100));
        var live = Live(("t1", "A.lnk", 0, 0), ("t2", "A.lnk", 0, 0));

        var plan = RestorePlanner.Build(layout, live, null);

        Assert.Equal(2, plan.Writes.Count);
        Assert.Equal((0, 100), (plan.Writes[0].X, plan.Writes[0].Y)); // 第一个实况拿 Y 较小的目标
        Assert.Equal((0, 400), (plan.Writes[1].X, plan.Writes[1].Y));
    }

    [Fact]
    public void 部分越界_只钳制越界项()
    {
        var layout = Layout(("A.lnk", 50, 50), ("B.lnk", 5000, 50));
        var live = Live(("a", "A.lnk", 0, 0), ("b", "B.lnk", 100, 0));

        var plan = RestorePlanner.Build(layout, live, new Workspace(0, 0, 1000, 1000));

        Assert.Equal(1, plan.ClampedCount);
        Assert.Equal((50, 50), (plan.Writes[0].X, plan.Writes[0].Y)); // 未动
        Assert.True(plan.Writes[1].X <= 1000);
    }

    [Fact]
    public void 全部越界_放弃钳制避免全量堆叠()
    {
        var icons = Enumerable.Range(0, 10).Select(i => ($"n{i}.lnk", 9000 + i, 50)).ToArray();
        var layout = Layout(icons);
        var live = Live(Enumerable.Range(0, 10).Select(i => ($"t{i}", $"n{i}.lnk", 0, 0)).ToArray());

        var plan = RestorePlanner.Build(layout, live, new Workspace(0, 0, 1000, 1000));

        Assert.Equal(0, plan.ClampedCount); // 启发式：全量越界视为坐标系不匹配
        Assert.Equal(9000, plan.Writes[0].X);
    }

    [Fact]
    public void 漂移比较_容差内不算_图标消失算()
    {
        var expected = new List<PlannedWrite>
        {
            new("A.lnk", "a", 100, 200),
            new("B.lnk", "b", 300, 400)
        };
        var live = Live(("a", "A.lnk", 108, 208)); // 8px 内

        var drifted = RestorePlanner.FindDrifted(expected, live);

        Assert.Single(drifted);
        Assert.Equal("B.lnk", drifted[0].Name); // A 在容差内；B 消失
    }

    [Fact]
    public void 缺失与未匹配统计()
    {
        var layout = Layout(("A.lnk", 0, 0), ("C.lnk", 100, 0)); // C 在桌面不存在
        var live = Live(("a", "A.lnk", 0, 0), ("x", "X.lnk", 0, 0)); // X 不在快照

        var plan = RestorePlanner.Build(layout, live, null);

        Assert.Equal(2, plan.CurrentIconCount); // A + X 两个实况图标
        Assert.Single(plan.Writes);
        Assert.Equal(["X.lnk"], plan.Missing);
        Assert.Equal(["C.lnk"], plan.UnmatchedTargets);
    }

    private sealed class Workspace : IWorkspaceBounds
    {
        private readonly (int, int, int, int) _bounds;

        public Workspace(int l, int t, int r, int b)
        {
            _bounds = (l, t, r, b);
        }

        public (int Left, int Top, int Right, int Bottom)? Read()
        {
            return _bounds;
        }
    }
}
