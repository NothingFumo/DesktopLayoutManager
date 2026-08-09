using DesktopLayoutManager.Core.Interop;
using DesktopLayoutManager.Core.Model;

namespace DesktopLayoutManager.Core.Services;

/// <summary>恢复结果摘要。</summary>
public sealed record RestoreResult(
    int CurrentIconCount,
    int RestoredCount,
    IReadOnlyList<string> Missing,
    IReadOnlyList<string> UnmatchedTargets);

/// <summary>
/// 按名称恢复布局（文档验证过的稳定路径）：从快照中按图标名匹配当前桌面图标并设置像素位置。
/// </summary>
public sealed class LayoutRestoreService
{
    private readonly DesktopListView _listView;

    public LayoutRestoreService(DesktopListView listView)
    {
        _listView = listView;
    }

    public RestoreResult Restore(Layout layout)
    {
        var targets = layout.Icons
            .OrderBy(i => i.PositionY)
            .ThenBy(i => i.PositionX)
            .ToList();
        var current = _listView.ReadIcons();

        // 名称 → 目标位置队列（同名图标按顺序消费）
        var queues = targets
            .GroupBy(t => t.Name)
            .ToDictionary(g => g.Key, g => new Queue<(int X, int Y)>(g.Select(t => (t.PositionX, t.PositionY))));

        int restored = 0;
        var missing = new List<string>();
        foreach (var icon in current)
        {
            if (queues.TryGetValue(icon.Name, out var queue) && queue.Count > 0)
            {
                var (x, y) = queue.Dequeue();
                _listView.SetPosition(icon.Index, x, y);
                restored++;
            }
            else
            {
                missing.Add(icon.Name);
            }
        }
        var unmatched = targets
            .Where(t => queues.TryGetValue(t.Name, out var q) && q.Count > 0)
            .Select(t => t.Name)
            .Distinct()
            .ToList();

        return new RestoreResult(current.Count, restored, missing, unmatched);
    }
}
