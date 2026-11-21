namespace DesktopLayoutManager.Core.Canvas;

/// <summary>框架无关的 32 位 ARGB 颜色（WinUI/WPF 各自转成自己的 Color 类型）。</summary>
public readonly record struct Argb(byte A, byte R, byte G, byte B);

/// <summary>
///     画布配色：选中 &gt; 隐藏 &gt; 已修改 &gt; 缺失 &gt; 未应用 &gt; 默认。
///     顺序即优先级，两个控件不再各写一套。
/// </summary>
public static class BlockPalette
{
    public static Argb GridCellStroke => new(36, 128, 128, 128);

    public static Argb Background(bool selected, bool hidden, bool dirty, bool missing, bool outOfSync)
    {
        if (selected) return new Argb(64, 0, 120, 212);
        if (hidden) return new Argb(40, 128, 128, 128);
        if (dirty) return new Argb(48, 200, 130, 0);
        if (missing) return new Argb(40, 200, 60, 60);
        return outOfSync ? new Argb(44, 140, 90, 210) : new Argb(24, 0, 120, 212);
    }

    public static Argb Border(bool selected, bool hidden, bool dirty, bool missing, bool outOfSync)
    {
        if (selected) return new Argb(255, 0, 120, 212);
        if (hidden) return new Argb(200, 150, 150, 150);
        if (dirty) return new Argb(220, 200, 130, 0);
        if (missing) return new Argb(200, 200, 60, 60);
        return outOfSync ? new Argb(220, 140, 90, 210) : new Argb(140, 0, 120, 212);
    }
}
