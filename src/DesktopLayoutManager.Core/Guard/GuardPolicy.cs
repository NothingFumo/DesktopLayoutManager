using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.Core.Guard;

public enum GuardAction
{
    None,
    Notify,
    Restore
}

/// <summary>一次守护决策：做什么 + 给用户看的原因（文案只在这里生成）。</summary>
public sealed record GuardDecision(GuardAction Action, string Message);

/// <summary>
///     守护策略：所有"是否动作/是否恢复"的判断集中在这里，纯函数、无 Timer、无桌面。
///     <see cref="LayoutGuard" /> 只负责调度（轮询、稳定窗口、线程、通知）。
/// </summary>
public static class GuardPolicy
{
    public static bool TopologyChanged(TopologySignature? previous, TopologySignature current)
    {
        return previous == null || previous.Key != current.Key;
    }

    /// <summary>稳定窗口是否已满足（连续 N 次同计数）。</summary>
    public static bool StabilityReached(int stableSamples, int requiredSamples)
    {
        return requiredSamples > 0 && stableSamples >= requiredSamples;
    }

    /// <summary>漂移判定：关闭/低于阈值 → None；达到阈值 → Restore（带说明）。</summary>
    public static GuardDecision EvaluateDrift(int drifted, int compared, GuardOptions options)
    {
        if (!options.DriftCheckEnabled) return new GuardDecision(GuardAction.None, "漂移检测已关闭");
        if (!LayoutDrift.ShouldRestore(drifted, compared, options.DriftThresholdRatio, options.DriftMinimumIcons))
            return new GuardDecision(GuardAction.None, "低于漂移阈值");

        return new GuardDecision(GuardAction.Restore, $"检测到布局漂移：{drifted}/{compared} 个图标偏离，正在自动恢复");
    }

    /// <summary>恢复前判定：无快照或质量不足 → Notify；否则 Restore。</summary>
    public static GuardDecision EvaluateRestore(RestorePreparation? preparation)
    {
        if (preparation == null)
            return new GuardDecision(GuardAction.Notify, "拓扑已变化，但当前拓扑/网格无可用快照，未恢复");

        if (!preparation.Accepted)
            return new GuardDecision(GuardAction.Notify,
                $"匹配「{preparation.Snapshot.Name}」质量不足（{preparation.Quality}），已跳过自动恢复");

        return new GuardDecision(GuardAction.Restore, $"匹配「{preparation.Snapshot.Name}」");
    }
}
