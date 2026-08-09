namespace DesktopLayoutManager.Core.Model;

/// <summary>
/// 一次保存的完整现场 = Layout + 屏幕状态 + 视图状态 + 原始 <c>IconLayouts</c> 字节。
/// 是恢复的唯一数据源。
/// </summary>
public sealed record Snapshot
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    public string Name { get; init; } = string.Empty;

    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.Now;

    public Layout Layout { get; init; } = new();

    public IReadOnlyList<ScreenState> Screens { get; init; } = [];

    public TopologySignature Topology { get; init; } = new();

    public ViewState? ViewState { get; init; }

    /// <summary>原始 IconLayouts 字节（base64 序列化），仅诊断用。</summary>
    public byte[]? IconLayoutsBytes { get; init; }

    public string? SourceFile { get; init; }
}

/// <summary>保存时的屏幕状态。</summary>
public sealed record ScreenState(
    string DeviceName,
    bool IsPrimary,
    Rect Bounds,
    Rect WorkingArea,
    int BitsPerPixel);
