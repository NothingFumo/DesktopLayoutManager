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
