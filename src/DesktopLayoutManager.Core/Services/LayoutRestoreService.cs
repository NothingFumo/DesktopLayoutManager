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

/// <summary>当前可用工作区（ListView 客户端坐标）；不可用时返回 null，恢复不做越界钳制。</summary>
public interface IWorkspaceBounds
{
    (int Left, int Top, int Right, int Bottom)? Read();
}

/// <summary>
///     ListView 客户端坐标下的可用区域。
///     实测：桌面 ListView 的客户端原点 = 虚拟桌面左上角，而不是虚拟坐标 (0,0)——
///     副屏位于左侧（X=-1920）时，图标客户端坐标整体 +1920。因此这里用显示器边界并集换算到客户端坐标，
///     而不是直接套用虚拟屏幕坐标（否则会把正常图标全部判为越界）。
/// </summary>
public sealed class ScreenWorkspaceBounds : IWorkspaceBounds
{
    public (int Left, int Top, int Right, int Bottom)? Read()
    {
        try
        {
            var screens = ScreenProbe.ReadScreens();
            if (screens.Count == 0) return null;

            var left = screens.Min(sc => sc.Bounds.X);
            var top = screens.Min(sc => sc.Bounds.Y);
            var right = screens.Max(sc => sc.Bounds.X + sc.Bounds.Width);
            var bottom = screens.Max(sc => sc.Bounds.Y + sc.Bounds.Height);
            if (right <= left || bottom <= top) return null;

            // 虚拟坐标 → ListView 客户端坐标
            return (0, 0, right - left, bottom - top);
        }
        catch
        {
            return null; // 枚举失败：宁可不动坐标
        }
    }
}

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
    private readonly IWorkspaceBounds _workspace;

    /// <param name="verifyDelay">写入后等待多久再回读；传 <see cref="TimeSpan.Zero" /> 可关闭校验。</param>
    /// <param name="workspace">越界钳制所用的工作区；默认取显示器工作区并集。</param>
    public LayoutRestoreService(IDesktopIcons desktop, TimeSpan? verifyDelay = null, IWorkspaceBounds? workspace = null)
    {
        _desktop = desktop;
        _verifyDelay = verifyDelay ?? DefaultVerifyDelay;
        _workspace = workspace ?? new ScreenWorkspaceBounds();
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

        // 网格/分辨率/缩放变化时，快照坐标可能落在当前桌面之外：先钳制回合法格再写
        var (effectiveWrites, clampedCount) = ClampToWorkspace(writes, current);

        // 一次批量写入：PIDL adapter 走 SelectAndPositionItems，ListView adapter 逐个 SetPosition
        var restored = effectiveWrites.Count == 0 ? 0 : _desktop.SetPositions(ToTargets(effectiveWrites));

        var retried = 0;
        var unsettled = new List<string>();
        if (effectiveWrites.Count > 0 && _verifyDelay > TimeSpan.Zero)
        {
            Thread.Sleep(_verifyDelay);
            var drifted = FindDrifted(effectiveWrites);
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

        return new RestoreResult(current.Count, restored, missing, unmatched, retried, unsettled, clampedCount);
    }

    /// <summary>
    ///     把目标坐标钳制到当前显示器工作区并集内。
    ///     只改正"落在屏幕之外"的坐标，范围内（含自由摆放）原样保留；工作区不可用时不做钳制。
    /// </summary>
    private (List<PlannedWrite> Writes, int Clamped) ClampToWorkspace(
        List<PlannedWrite> writes, IReadOnlyList<DesktopIconHandle> live)
    {
        if (writes.Count == 0) return (writes, 0);

        var bounds = _workspace.Read();
        if (bounds == null) return (writes, 0);

        var (left, top, right, bottom) = bounds.Value;
        if (right <= left || bottom <= top) return (writes, 0);

        // 图标占位宽度：优先用当前实况步长，退化时用 48px 兜底
        var geometry = live.Count > 0 ? LayoutGeometryCalculator.FromHandles(live) : null;
        var iconWidth = geometry is { CellWidth: > 1 } ? (int)Math.Min(geometry.CellWidth, 256) : 48;
        var iconHeight = geometry is { CellHeight: > 1 } ? (int)Math.Min(geometry.CellHeight, 256) : 48;
        var maxX = Math.Max(left, right - iconWidth);
        var maxY = Math.Max(top, bottom - iconHeight);

        var clamped = 0;
        var result = new List<PlannedWrite>(writes.Count);
        foreach (var write in writes)
        {
            var x = Math.Min(Math.Max(write.X, left), maxX);
            var y = Math.Min(Math.Max(write.Y, top), maxY);
            if (x == write.X && y == write.Y)
            {
                result.Add(write);
                continue;
            }

            result.Add(write with { X = x, Y = y });
            clamped++;
        }

        // 坐标系假设可能不成立（例如远程会话/特殊 DPI）：全部越界时放弃钳制，
        // 宁可保持原坐标，也不要把整套图标堆到一处。
        if (clamped == writes.Count && writes.Count > 8) return (writes, 0);

        return (result, clamped);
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
