using DesktopLayoutManager.Core.Interop;
using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.Tests;

/// <summary>恢复写入后的回读校验与一次性重试（Explorer 二次重排的现实场景）。</summary>
public class LayoutRestoreServiceTests
{
    private static Layout TwoIcons()
    {
        return new Layout
        {
            Grid = new Grid(2, 1),
            Icons =
            [
                new IconEntry("A.lnk", 100, 200, 0, 0, IconKind.Item),
                new IconEntry("B.lnk", 300, 400, 1, 0, IconKind.Item)
            ]
        };
    }

    private static MutableDesktop DesktopWithIcons()
    {
        var desktop = new MutableDesktop();
        desktop.Items.Add(new DesktopIconHandle("a", "A.lnk", 0, 0));
        desktop.Items.Add(new DesktopIconHandle("b", "B.lnk", 0, 0));
        return desktop;
    }

    [Fact]
    public void 正常恢复_一次写入成功不重试()
    {
        var desktop = DesktopWithIcons();

        var result = new LayoutRestoreService(desktop, TimeSpan.FromMilliseconds(1)).Restore(TwoIcons());

        Assert.Equal(2, result.RestoredCount);
        Assert.Equal(0, result.RetriedCount);
        Assert.Empty(result.Unsettled ?? []);
        Assert.Equal(1, desktop.SetCalls);
        Assert.Equal((100, 200), (desktop.Items[0].X, desktop.Items[0].Y));
        Assert.Equal((300, 400), (desktop.Items[1].X, desktop.Items[1].Y));
    }

    [Fact]
    public void 写入被Explorer覆盖_自动重试一次并落位()
    {
        var desktop = DesktopWithIcons();
        desktop.IgnoreWrites = 1; // 第一次写入被丢掉

        var result = new LayoutRestoreService(desktop, TimeSpan.FromMilliseconds(1)).Restore(TwoIcons());

        Assert.Equal(2, result.RetriedCount); // 两个图标都发现偏差
        Assert.Empty(result.Unsettled ?? []);
        Assert.Equal(2, desktop.SetCalls); // 原始 + 重试
        Assert.Equal((100, 200), (desktop.Items[0].X, desktop.Items[0].Y));
    }

    [Fact]
    public void 重试后仍被覆盖_报告Unsettled()
    {
        var desktop = DesktopWithIcons();
        desktop.IgnoreWrites = 2; // 原始与重试都丢

        var result = new LayoutRestoreService(desktop, TimeSpan.FromMilliseconds(1)).Restore(TwoIcons());

        Assert.Equal(2, result.RetriedCount);
        Assert.Equal(["A.lnk", "B.lnk"], (result.Unsettled ?? []).OrderBy(n => n).ToArray());
        Assert.Equal((0, 0), (desktop.Items[0].X, desktop.Items[0].Y));
    }

    [Fact]
    public void 关闭校验时_只写一次()
    {
        var desktop = DesktopWithIcons();
        desktop.IgnoreWrites = 1;

        var result = new LayoutRestoreService(desktop, TimeSpan.Zero).Restore(TwoIcons());

        Assert.Equal(0, result.RetriedCount);
        Assert.Equal(1, desktop.SetCalls);
    }

    [Fact]
    public void 桌面缺失的目标图标_只恢复存在的()
    {
        var desktop = new MutableDesktop();
        desktop.Items.Add(new DesktopIconHandle("a", "A.lnk", 0, 0));

        var result = new LayoutRestoreService(desktop, TimeSpan.FromMilliseconds(1)).Restore(TwoIcons());

        Assert.Equal(1, result.RestoredCount);
        Assert.Equal(1, result.CurrentIconCount);
        Assert.Equal(["B.lnk"], result.UnmatchedTargets);
    }

    private static MutableDesktop DesktopGrid2x2()
    {
        // 实况几何：origin=(100,200)，步长 95x112
        var desktop = new MutableDesktop();
        desktop.Items.Add(new DesktopIconHandle("a", "A.lnk", 100, 200));
        desktop.Items.Add(new DesktopIconHandle("b", "B.lnk", 195, 200));
        desktop.Items.Add(new DesktopIconHandle("c", "C.lnk", 100, 312));
        desktop.Items.Add(new DesktopIconHandle("d", "D.lnk", 195, 312));
        return desktop;
    }

    private static Layout Target(string name, int x, int y)
    {
        return new Layout
        {
            Grid = new Grid(2, 2),
            Icons = [new IconEntry(name, x, y, 0, 0, IconKind.Item)]
        };
    }

    [Fact]
    public void 范围内自由坐标_原样写入不吸附网格()
    {
        var desktop = DesktopGrid2x2();
        var service = new LayoutRestoreService(desktop, TimeSpan.FromMilliseconds(1),
            new FixedWorkspace(0, 0, 4000, 4000));

        var result = service.Restore(Target("A.lnk", 105, 205));

        Assert.Equal(0, result.ClampedCount);
        Assert.Equal((105, 205), (desktop.Items[0].X, desktop.Items[0].Y)); // 未被吸附到 (100,200)
    }

    [Fact]
    public void 目标超出工作区右侧_钳制到可见范围()
    {
        var desktop = DesktopGrid2x2();
        var service = new LayoutRestoreService(desktop, TimeSpan.FromMilliseconds(1),
            new FixedWorkspace(0, 0, 1000, 1000));

        // 旧网格 19 列 → 目标 X=5000；工作区 1000，图标宽 95 → 上限 905
        var result = service.Restore(Target("A.lnk", 5000, 200));

        Assert.Equal(1, result.ClampedCount);
        Assert.Equal((905, 200), (desktop.Items[0].X, desktop.Items[0].Y));
    }

    [Fact]
    public void 负方向越界_钳制到工作区左上()
    {
        var desktop = DesktopGrid2x2();
        var service = new LayoutRestoreService(desktop, TimeSpan.FromMilliseconds(1),
            new FixedWorkspace(0, 0, 1000, 1000));

        var result = service.Restore(Target("A.lnk", -500, -300));

        Assert.Equal(1, result.ClampedCount);
        Assert.Equal((0, 0), (desktop.Items[0].X, desktop.Items[0].Y));
    }

    [Fact]
    public void 工作区不可用_不做钳制()
    {
        var desktop = DesktopGrid2x2();
        var service = new LayoutRestoreService(desktop, TimeSpan.FromMilliseconds(1), new NoWorkspace());

        var result = service.Restore(Target("A.lnk", 5000, 200));

        Assert.Equal(0, result.ClampedCount);
        Assert.Equal((5000, 200), (desktop.Items[0].X, desktop.Items[0].Y));
    }

    private sealed class FixedWorkspace : IWorkspaceBounds
    {
        private readonly (int Left, int Top, int Right, int Bottom) _bounds;

        public FixedWorkspace(int left, int top, int right, int bottom)
        {
            _bounds = (left, top, right, bottom);
        }

        public (int Left, int Top, int Right, int Bottom)? Read()
        {
            return _bounds;
        }
    }

    private sealed class NoWorkspace : IWorkspaceBounds
    {
        public (int Left, int Top, int Right, int Bottom)? Read()
        {
            return null;
        }
    }

    private sealed class MutableDesktop : IDesktopIcons
    {
        public List<DesktopIconHandle> Items { get; } = [];
        public int SetCalls { get; private set; }

        /// <summary>前 N 次写入被丢弃（模拟 Explorer 覆盖）。</summary>
        public int IgnoreWrites { get; set; }

        public IReadOnlyList<DesktopIconHandle> ReadIcons()
        {
            return Items.ToList();
        }

        public int SetPositions(IReadOnlyList<(string Token, int X, int Y)> targets)
        {
            SetCalls++;
            if (SetCalls <= IgnoreWrites) return 0;

            var applied = 0;
            foreach (var (token, x, y) in targets)
            {
                var index = Items.FindIndex(h => h.Token == token);
                if (index < 0) continue;

                Items[index] = Items[index] with { X = x, Y = y };
                applied++;
            }

            return applied;
        }
    }
}
