using DesktopLayoutManager.Core.Interop;
using DesktopLayoutManager.Core.Model;

namespace DesktopLayoutManager.Core.Services;

/// <summary>一条待写入的恢复项（按名称匹配到句柄后的目标像素）。</summary>
public readonly record struct PlannedWrite(string Name, string Token, int X, int Y);

/// <summary>
///     恢复计划：写入项 + 钳制/缺失/未匹配统计。
///     纯函数产物——不碰桌面、不等待，可对任意快照与实况组合断言。
/// </summary>
public sealed record RestorePlan(
    int CurrentIconCount,
    IReadOnlyList<PlannedWrite> Writes,
    int ClampedCount,
    IReadOnlyList<string> Missing,
    IReadOnlyList<string> UnmatchedTargets);

/// <summary>当前可用工作区（ListView 客户端坐标）；不可用时返回 null，恢复不做越界钳制。</summary>
public interface IWorkspaceBounds
{
    (int Left, int Top, int Right, int Bottom)? Read();
}

/// <summary>
///     ListView 客户端坐标下的可用区域。
///     实测：桌面 ListView 的客户端原点 = 虚拟桌面左上角，而不是虚拟坐标 (0,0)——
///     副屏位于左侧（X=-1920）时，图标客户端坐标整体 +1920。因此用显示器边界并集换算到客户端坐标。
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

            return (0, 0, right - left, bottom - top); // 虚拟坐标 → ListView 客户端坐标
        }
        catch
        {
            return null; // 枚举失败：宁可不动坐标
        }
    }
}

/// <summary>
///     恢复计划的构建与校验：名称匹配 → 越界钳制 → 漂移比较。
///     所有策略都在这里，执行器只负责写入与等待。
/// </summary>
public static class RestorePlanner
{
    /// <summary>构建计划：按 Y→X 排序目标，同名图标按顺序消费。</summary>
    public static RestorePlan Build(Layout layout, IReadOnlyList<DesktopIconHandle> live, IWorkspaceBounds? workspace)
    {
        var targets = layout.Icons
            .OrderBy(i => i.PositionY)
            .ThenBy(i => i.PositionX)
            .ToList();

        var queues = targets
            .GroupBy(t => t.Name)
            .ToDictionary(g => g.Key, g => new Queue<(int X, int Y)>(g.Select(t => (t.PositionX, t.PositionY))));

        var writes = new List<PlannedWrite>();
        var missing = new List<string>();
        foreach (var icon in live)
            if (queues.TryGetValue(icon.Name, out var queue) && queue.Count > 0)
            {
                var (x, y) = queue.Dequeue();
                writes.Add(new PlannedWrite(icon.Name, icon.Token, x, y));
            }
            else
            {
                missing.Add(icon.Name);
            }

        var (effective, clamped) = ClampToWorkspace(writes, live, workspace);

        var unmatched = targets
            .Where(t => queues.TryGetValue(t.Name, out var q) && q.Count > 0)
            .Select(t => t.Name)
            .Distinct()
            .ToList();

        return new RestorePlan(live.Count, effective, clamped, missing, unmatched);
    }

    /// <summary>回读后找出未落到目标位置的写入（图标消失也算未落位）。</summary>
    public static IReadOnlyList<PlannedWrite> FindDrifted(
        IReadOnlyList<PlannedWrite> expected, IReadOnlyList<DesktopIconHandle> live)
    {
        var drifted = new List<PlannedWrite>();
        foreach (var write in expected)
        {
            var icon = live.FirstOrDefault(i => i.Name == write.Name);
            if (icon == null)
            {
                drifted.Add(write); // 图标消失：保留原 token 再试一次，仍失败则报告
                continue;
            }

            if (Math.Abs(icon.X - write.X) > LayoutRestoreService.VerifyTolerancePx ||
                Math.Abs(icon.Y - write.Y) > LayoutRestoreService.VerifyTolerancePx)
                drifted.Add(write with { Token = icon.Token }); // token 可能已变，用当前句柄
        }

        return drifted;
    }

    /// <summary>
    ///     把目标坐标钳制到当前显示器工作区并集内。
    ///     只改正"落在屏幕之外"的坐标，范围内（含自由摆放）原样保留；工作区不可用时不做钳制。
    /// </summary>
    private static (List<PlannedWrite> Writes, int Clamped) ClampToWorkspace(
        List<PlannedWrite> writes, IReadOnlyList<DesktopIconHandle> live, IWorkspaceBounds? workspace)
    {
        if (writes.Count == 0 || workspace == null) return (writes, 0);

        var bounds = workspace.Read();
        if (bounds == null) return (writes, 0);

        var (left, top, right, bottom) = bounds.Value;
        if (right <= left || bottom <= top) return (writes, 0);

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

        // 坐标系假设可能不成立（远程会话/特殊 DPI）：全部越界时放弃钳制，宁可保持原坐标
        if (clamped == writes.Count && writes.Count > 8) return (writes, 0);

        return (result, clamped);
    }
}
