using DesktopLayoutManager.Core.Interop;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.Tests;

/// <summary>布局漂移判定：容差、基线缺失、阈值与最小数量。</summary>
public class LayoutDriftTests
{
    private static Dictionary<string, (int X, int Y)> Baseline(params (string Name, int X, int Y)[] items)
    {
        return items.ToDictionary(i => i.Name, i => (i.X, i.Y), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void 容差内偏移_不计入漂移()
    {
        var live = new List<DesktopIconHandle> { new("t1", "A.lnk", 108, 208) };
        var baseline = Baseline(("A.lnk", 100, 200));

        var drifted = LayoutDrift.CountDrifted(live, baseline, out var compared);

        Assert.Equal(1, compared);
        Assert.Equal(0, drifted); // 8px 以内视为同位置
    }

    [Fact]
    public void 超过容差_计入漂移_缺失图标不计比较()
    {
        var live = new List<DesktopIconHandle>
        {
            new("t1", "A.lnk", 400, 400),
            new("t2", "Extra.lnk", 0, 0)
        };
        var baseline = Baseline(("A.lnk", 100, 200));

        var drifted = LayoutDrift.CountDrifted(live, baseline, out var compared);

        Assert.Equal(1, compared);
        Assert.Equal(1, drifted);
    }

    [Fact]
    public void 大面积偏离_达到阈值触发恢复()
    {
        Assert.True(LayoutDrift.ShouldRestore(drifted: 80, compared: 90, ratio: 0.8, minimumIcons: 5));
        Assert.True(LayoutDrift.ShouldRestore(drifted: 5, compared: 6, ratio: 0.8, minimumIcons: 5));
    }

    [Fact]
    public void 少量手动调整_不触发恢复()
    {
        Assert.False(LayoutDrift.ShouldRestore(drifted: 4, compared: 90, ratio: 0.8, minimumIcons: 5));
        Assert.False(LayoutDrift.ShouldRestore(drifted: 20, compared: 90, ratio: 0.8, minimumIcons: 5));
    }

    [Fact]
    public void 无基线或无可比图标_不触发()
    {
        Assert.False(LayoutDrift.ShouldRestore(drifted: 0, compared: 0, ratio: 0.8, minimumIcons: 5));
        Assert.False(LayoutDrift.ShouldRestore(drifted: 10, compared: 0, ratio: 0.8, minimumIcons: 5));
    }
}
