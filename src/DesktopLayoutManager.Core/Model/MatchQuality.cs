namespace DesktopLayoutManager.Core.Model;

/// <summary>
///     快照与当前图标的匹配质量。用于自动恢复保护：
///     质量过低或数量偏差过大时禁止自动恢复（避免用错快照打乱桌面）。
/// </summary>
public sealed record MatchQuality(int Matched, int SnapshotCount, int CurrentCount)
{
    /// <summary>匹配比例：匹配数 / 两集合较大者。</summary>
    public double Ratio => SnapshotCount == 0 && CurrentCount == 0
        ? 0
        : (double)Matched / Math.Max(SnapshotCount, CurrentCount);

    /// <summary>图标数量相对偏差：|快照-当前| / 快照数。</summary>
    public double CountDeviation => SnapshotCount == 0
        ? CurrentCount == 0 ? 0 : 1
        : (double)Math.Abs(SnapshotCount - CurrentCount) / SnapshotCount;

    /// <summary>是否达到自动恢复保护阈值（默认：匹配 ≥80% 且数量偏差 ≤20%）。</summary>
    public bool IsAcceptable(double minRatio = 0.8, double maxDeviation = 0.2)
    {
        return Ratio >= minRatio && CountDeviation <= maxDeviation;
    }

    public override string ToString()
    {
        return $"{Matched}/{Math.Max(SnapshotCount, CurrentCount)} (偏差 {CountDeviation:P0})";
    }
}

/// <summary>从两组图标名称计算匹配质量。</summary>
public static class MatchQualityCalculator
{
    public static MatchQuality Calculate(
        IReadOnlyCollection<string> snapshotNames,
        IReadOnlyCollection<string> currentNames)
    {
        var current = currentNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var matched = snapshotNames.Count(n => current.Contains(n));
        return new MatchQuality(matched, snapshotNames.Count, currentNames.Count);
    }
}