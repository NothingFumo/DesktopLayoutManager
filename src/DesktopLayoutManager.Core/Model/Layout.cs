namespace DesktopLayoutManager.Core.Model;

/// <summary>
///     逻辑布局 = 图标名称到网格单元的集合。与像素坐标无关。
/// </summary>
public sealed record Layout
{
    public Grid Grid { get; init; } = new(0, 0);

    public IReadOnlyList<IconEntry> Icons { get; init; } = [];
}