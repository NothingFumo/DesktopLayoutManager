namespace DesktopLayoutManager.Core.Model;

/// <summary>
///     除图标位置外的桌面视图设置集合（来自 Shell Bags 的 ViewState 值）。
/// </summary>
public sealed record ViewState
{
    public uint FFlags { get; init; }

    public int IconSize { get; init; }

    public byte[]? Sort { get; init; }

    public int LogicalViewMode { get; init; }

    public int Mode { get; init; }

    public int GroupView { get; init; }
}