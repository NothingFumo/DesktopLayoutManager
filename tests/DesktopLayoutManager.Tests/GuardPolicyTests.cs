using DesktopLayoutManager.Core.Guard;
using DesktopLayoutManager.Core.Interop;
using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.Tests;

/// <summary>守护策略：拓扑变化、稳定窗口、漂移、恢复质量门的决策表（无需 Timer / 桌面）。</summary>
public class GuardPolicyTests
{
    private static TopologySignature Sig(int left)
    {
        // Key 由 ScreenCount/Primary/Dpi/Screens 计算：用左边界区分不同拓扑
        return new TopologySignature
        {
            ScreenCount = 2,
            PrimaryScreenIndex = 0,
            Dpi = 120,
            Screens = [new ScreenBounds("D1", left, 0, 1920, 1080)]
        };
    }

    [Fact]
    public void 拓扑变化判定_无历史视为变化_相同不算()
    {
        var a = Sig(0);
        var b = Sig(100);

        Assert.True(GuardPolicy.TopologyChanged(null, a));
        Assert.True(GuardPolicy.TopologyChanged(a, b));
        Assert.False(GuardPolicy.TopologyChanged(a, Sig(0)));
    }

    [Fact]
    public void 稳定窗口_达到次数才算就绪()
    {
        Assert.False(GuardPolicy.StabilityReached(5, 6));
        Assert.True(GuardPolicy.StabilityReached(6, 6));
        Assert.False(GuardPolicy.StabilityReached(10, 0)); // 0 样本无意义
    }

    [Fact]
    public void 漂移_关闭时不动作()
    {
        var decision = GuardPolicy.EvaluateDrift(90, 100, new GuardOptions { DriftCheckEnabled = false });
        Assert.Equal(GuardAction.None, decision.Action);
    }

    [Fact]
    public void 漂移_低于阈值不动作_达到阈值恢复()
    {
        var options = new GuardOptions { DriftThresholdRatio = 0.8, DriftMinimumIcons = 5 };

        Assert.Equal(GuardAction.None, GuardPolicy.EvaluateDrift(20, 100, options).Action);
        Assert.Equal(GuardAction.None, GuardPolicy.EvaluateDrift(4, 100, options).Action); // 数量不足

        var hit = GuardPolicy.EvaluateDrift(85, 100, options);
        Assert.Equal(GuardAction.Restore, hit.Action);
        Assert.Contains("85/100", hit.Message);
    }

    [Fact]
    public void 恢复判定_无快照只通知()
    {
        var decision = GuardPolicy.EvaluateRestore(null);

        Assert.Equal(GuardAction.Notify, decision.Action);
        Assert.Contains("无可用快照", decision.Message);
    }

    [Fact]
    public void 恢复判定_质量不足只通知_达标则恢复()
    {
        var snapshot = new Snapshot { Name = "测试快照" };
        var live = new List<DesktopIconHandle> { new("a", "A.lnk", 0, 0) };

        var rejected = GuardPolicy.EvaluateRestore(new RestorePreparation(
            snapshot, new Grid(1, 1), new TopologySignature(), live,
            new MatchQuality(0, 1, 1), false));

        Assert.Equal(GuardAction.Notify, rejected.Action);
        Assert.Contains("质量不足", rejected.Message);

        var accepted = GuardPolicy.EvaluateRestore(new RestorePreparation(
            snapshot, new Grid(1, 1), new TopologySignature(), live,
            new MatchQuality(1, 1, 1), true));

        Assert.Equal(GuardAction.Restore, accepted.Action);
        Assert.Contains("测试快照", accepted.Message);
    }
}
