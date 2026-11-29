using DesktopLayoutManager.Core.Interop;

namespace DesktopLayoutManager.Core.Services;

/// <summary>
///     布局漂移判定：拓扑签名未变，但图标位置相对基线大面积改变
///     （典型场景：Explorer 重启/崩溃重启后重新排布，守护原逻辑不会触发）。
/// </summary>
public static class LayoutDrift
{
    /// <summary>位置偏差容差（像素）。</summary>
    public const int TolerancePx = 8;

    /// <summary>统计相对基线偏移超过容差的图标数；<paramref name="compared" /> 为基线中存在的同名图标数。</summary>
    public static int CountDrifted(
        IReadOnlyList<DesktopIconHandle> live,
        IReadOnlyDictionary<string, (int X, int Y)> baseline,
        out int compared)
    {
        var drifted = 0;
        compared = 0;
        foreach (var icon in live)
        {
            if (!baseline.TryGetValue(icon.Name, out var position)) continue;

            compared++;
            if (Math.Abs(icon.X - position.X) > TolerancePx || Math.Abs(icon.Y - position.Y) > TolerancePx)
                drifted++;
        }

        return drifted;
    }

    /// <summary>
    ///     是否达到自动恢复条件：偏离数 ≥ <paramref name="minimumIcons" /> 且
    ///     偏离占比 ≥ <paramref name="ratio" />（默认 80%，避免用户少量手动调整触发恢复）。
    /// </summary>
    public static bool ShouldRestore(int drifted, int compared, double ratio, int minimumIcons)
    {
        return compared > 0 && drifted >= minimumIcons && drifted >= compared * ratio;
    }
}
