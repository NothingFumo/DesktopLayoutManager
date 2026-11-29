using DesktopLayoutManager.Core.Interop;
using DesktopLayoutManager.Core.Model;

namespace DesktopLayoutManager.Core.Services;

/// <summary>恢复结果摘要。</summary>
/// <param name="RetriedCount">回读校验发现偏差后重试写入的数量（0 表示一次成功）。</param>
/// <param name="Unsettled">重试后仍未落到目标位置的图标名（Explorer 拒绝或图标已消失）。</param>
/// <param name="ClampedCount">
///     目标坐标超出当前桌面几何范围、被钳制回最近合法格的数量（网格/分辨率/缩放变化时发生）。
/// </param>
public sealed record RestoreResult(
    int CurrentIconCount,
    int RestoredCount,
    IReadOnlyList<string> Missing,
    IReadOnlyList<string> UnmatchedTargets,
    int RetriedCount = 0,
    IReadOnlyList<string>? Unsettled = null,
    int ClampedCount = 0);

/// <summary>
///     按名称恢复布局（文档验证过的稳定路径）：从快照中按图标名匹配当前桌面图标并设置像素位置。
///     写入后回读校验：Explorer 可能在写入后再次重排，偏差超过容差时自动重试一次。
/// </summary>
public sealed class LayoutRestoreService
{
    /// <summary>回读校验容差（像素）。</summary>
    public const int VerifyTolerancePx = 8;

    private static readonly TimeSpan DefaultVerifyDelay = TimeSpan.FromMilliseconds(120);

    private readonly IDesktopIcons _desktop;
    private readonly TimeSpan _verifyDelay;
    private readonly Action<TimeSpan> _wait;
    private readonly IWorkspaceBounds? _workspace;

    /// <param name="verifyDelay">写入后等待多久再回读；传 <see cref="TimeSpan.Zero" /> 可关闭校验。</param>
    /// <param name="workspace">越界钳制所用的工作区；默认取显示器边界并集。</param>
    /// <param name="wait">等待实现；测试可注入无操作版本，去掉真实 Thread.Sleep。</param>
    public LayoutRestoreService(IDesktopIcons desktop, TimeSpan? verifyDelay = null,
        IWorkspaceBounds? workspace = null, Action<TimeSpan>? wait = null)
    {
        _desktop = desktop;
        _verifyDelay = verifyDelay ?? DefaultVerifyDelay;
        _workspace = workspace ?? new ScreenWorkspaceBounds();
        _wait = wait ?? (delay => Thread.Sleep(delay));
    }

    public RestoreResult Restore(Layout layout)
    {
        var live = _desktop.ReadIcons();
        var plan = RestorePlanner.Build(layout, live, _workspace);

        var restored = plan.Writes.Count == 0 ? 0 : _desktop.SetPositions(ToTargets(plan.Writes));

        var retried = 0;
        var unsettled = new List<string>();
        if (plan.Writes.Count > 0 && _verifyDelay > TimeSpan.Zero)
        {
            _wait(_verifyDelay);
            var drifted = RestorePlanner.FindDrifted(plan.Writes, _desktop.ReadIcons());
            if (drifted.Count > 0)
            {
                retried = drifted.Count;
                _desktop.SetPositions(ToTargets(drifted));

                _wait(_verifyDelay);
                unsettled = RestorePlanner.FindDrifted(drifted, _desktop.ReadIcons())
                    .Select(w => w.Name)
                    .ToList();
            }
        }

        return new RestoreResult(plan.CurrentIconCount, restored, plan.Missing, plan.UnmatchedTargets,
            retried, unsettled, plan.ClampedCount);
    }

    private static List<(string Token, int X, int Y)> ToTargets(IEnumerable<PlannedWrite> writes)
    {
        return writes.Select(w => (w.Token, w.X, w.Y)).ToList();
    }
}
