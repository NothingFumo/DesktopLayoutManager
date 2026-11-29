using DesktopLayoutManager.Core.Interop;
using DesktopLayoutManager.Core.Model;

namespace DesktopLayoutManager.Core.Services;

/// <summary>恢复结果摘要。</summary>
/// <param name="RetriedCount">回读校验发现偏差后重试写入的数量（0 表示一次成功）。</param>
/// <param name="Unsettled">重试后仍未落到目标位置的图标名（Explorer 拒绝或图标已消失）。</param>
public sealed record RestoreResult(
    int CurrentIconCount,
    int RestoredCount,
    IReadOnlyList<string> Missing,
    IReadOnlyList<string> UnmatchedTargets,
    int RetriedCount = 0,
    IReadOnlyList<string>? Unsettled = null);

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

    /// <param name="verifyDelay">写入后等待多久再回读；传 <see cref="TimeSpan.Zero" /> 可关闭校验。</param>
    public LayoutRestoreService(IDesktopIcons desktop, TimeSpan? verifyDelay = null)
    {
        _desktop = desktop;
        _verifyDelay = verifyDelay ?? DefaultVerifyDelay;
    }

    public RestoreResult Restore(Layout layout)
    {
        var targets = layout.Icons
            .OrderBy(i => i.PositionY)
            .ThenBy(i => i.PositionX)
            .ToList();
        var current = _desktop.ReadIcons();

        // 名称 → 目标位置队列（同名图标按顺序消费）
        var queues = targets
            .GroupBy(t => t.Name)
            .ToDictionary(g => g.Key, g => new Queue<(int X, int Y)>(g.Select(t => (t.PositionX, t.PositionY))));

        var writes = new List<PlannedWrite>();
        var missing = new List<string>();
        foreach (var icon in current)
            if (queues.TryGetValue(icon.Name, out var queue) && queue.Count > 0)
            {
                var (x, y) = queue.Dequeue();
                writes.Add(new PlannedWrite(icon.Name, icon.Token, x, y));
            }
            else
            {
                missing.Add(icon.Name);
            }

        // 一次批量写入：PIDL adapter 走 SelectAndPositionItems，ListView adapter 逐个 SetPosition
        var restored = writes.Count == 0 ? 0 : _desktop.SetPositions(ToTargets(writes));

        var retried = 0;
        var unsettled = new List<string>();
        if (writes.Count > 0 && _verifyDelay > TimeSpan.Zero)
        {
            Thread.Sleep(_verifyDelay);
            var drifted = FindDrifted(writes);
            if (drifted.Count > 0)
            {
                retried = drifted.Count;
                _desktop.SetPositions(ToTargets(drifted));

                Thread.Sleep(_verifyDelay);
                unsettled = FindDrifted(drifted).Select(w => w.Name).ToList();
            }
        }

        var unmatched = targets
            .Where(t => queues.TryGetValue(t.Name, out var q) && q.Count > 0)
            .Select(t => t.Name)
            .Distinct()
            .ToList();

        return new RestoreResult(current.Count, restored, missing, unmatched, retried, unsettled);
    }

    /// <summary>回读当前桌面，找出未落到目标位置的写入（图标消失也算未落位）。</summary>
    private List<PlannedWrite> FindDrifted(IReadOnlyList<PlannedWrite> expected)
    {
        var live = _desktop.ReadIcons();
        var drifted = new List<PlannedWrite>();
        foreach (var write in expected)
        {
            var icon = live.FirstOrDefault(i => i.Name == write.Name);
            if (icon == null)
            {
                drifted.Add(write); // 图标消失：保留原 token 再试一次，仍失败则报告
                continue;
            }

            if (Math.Abs(icon.X - write.X) > VerifyTolerancePx || Math.Abs(icon.Y - write.Y) > VerifyTolerancePx)
                drifted.Add(write with { Token = icon.Token }); // token 可能已变，用当前句柄
        }

        return drifted;
    }

    private static List<(string Token, int X, int Y)> ToTargets(IEnumerable<PlannedWrite> writes)
    {
        return writes.Select(w => (w.Token, w.X, w.Y)).ToList();
    }

    private readonly record struct PlannedWrite(string Name, string Token, int X, int Y);
}
