using DesktopLayoutManager.Core.Model;

namespace DesktopLayoutManager.Core.Services;

/// <summary>
///     快照选择规则：模式覆盖 &gt; 网格相同 &gt; 拓扑签名。
///     纯函数：同样的候选与输入必须得到同样的结果——这是 5 个调用方（守护 + 4 条 UI 路径）一致性的前提。
/// </summary>
public static class SnapshotMatcher
{
    public static Snapshot? Select(
        IReadOnlyList<Snapshot> candidates,
        Grid grid,
        TopologySignature topology,
        DisplayMode? currentMode)
    {
        if (candidates.Count == 0) return null;

        // 1) 用户标注了「此快照仅用于某显示模式」且与当前模式一致
        if (currentMode is { } mode)
        {
            var byOverride = candidates.FirstOrDefault(s => s.DisplayModeOverride == mode);
            if (byOverride != null) return byOverride;
        }

        // 2) 网格相同（文档实测：扩展/仅电脑/复制常常同网格）
        if (grid.Columns > 0 && grid.Rows > 0)
        {
            var byGrid = candidates.FirstOrDefault(s =>
                s.Layout.Grid.Columns == grid.Columns && s.Layout.Grid.Rows == grid.Rows);
            if (byGrid != null) return byGrid;
        }

        // 3) 拓扑签名相同
        return candidates.FirstOrDefault(s => s.Topology.Key == topology.Key);
    }
}
