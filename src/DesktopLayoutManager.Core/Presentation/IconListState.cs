namespace DesktopLayoutManager.Core.Presentation;

/// <summary>图标列表行需要向 presentation 暴露的最小面。</summary>
public interface IIconListRow
{
    string Name { get; }

    bool IsHidden { get; }
}

/// <summary>
///     图标列表的过滤与计数：全量行 + 当前可见行 + 状态文案。
///     两个壳共用同一份过滤语义（不区分大小写、空查询还原）。
/// </summary>
public sealed class IconListState<TRow> where TRow : IIconListRow
{
    public IReadOnlyList<TRow> All { get; private set; } = [];

    public IReadOnlyList<TRow> Visible { get; private set; } = [];

    public int TotalCount => All.Count;

    public int VisibleCount => Visible.Count;

    public int HiddenCount => All.Count(r => r.IsHidden);

    public void Reset(IReadOnlyList<TRow> rows)
    {
        All = rows;
        Visible = rows;
    }

    /// <summary>按名称过滤；空/空白查询显示全部。</summary>
    public void Filter(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            Visible = All;
            return;
        }

        var trimmed = query.Trim();
        Visible = All
            .Where(r => r.Name.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase) >= 0)
            .ToList();
    }

    /// <summary>图标管理页状态栏文案。</summary>
    public string StatusText(int selectedCount)
    {
        return $"共 {TotalCount} 个图标 · 显示 {VisibleCount} 个 · 隐藏 {HiddenCount} 个 · 选中 {selectedCount} 个";
    }
}
