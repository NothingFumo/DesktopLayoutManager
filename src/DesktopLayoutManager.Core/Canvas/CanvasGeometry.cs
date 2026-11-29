using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.Core.Canvas;

/// <summary>画布密度：无真实几何时的固定网格步长。</summary>
public enum CanvasDensity
{
    Normal,
    Compact
}

/// <summary>
///     画布几何：真实桌面几何（<see cref="LayoutGeometry" />）优先，否则按密度固定网格。
///     块位置、块尺寸、图标尺寸、字号、内容尺寸、命中格、适配缩放全部在这里定义一次，
///     WinUI 与 WPF 两个控件只负责把结果画出来。
/// </summary>
public sealed class CanvasGeometry
{
    /// <summary>画布四周留白（块位置与命中测试都以此偏移）。</summary>
    public const double Pad = 8;

    public const double MinZoom = 0.4;
    public const double MaxZoom = 3.0;

    private readonly double _cellHeight;
    private readonly double _cellWidth;
    private readonly LayoutGeometry? _real;

    public CanvasGeometry(LayoutGeometry? real, CanvasDensity density = CanvasDensity.Normal)
    {
        _real = real;
        (_cellWidth, _cellHeight) = density == CanvasDensity.Compact ? (64.0, 76.0) : (96.0, 112.0);
        IconSize = real != null ? 40 : density == CanvasDensity.Compact ? 32 : 40;
        FontSize = real != null ? 11 : density == CanvasDensity.Compact ? 9 : 11;
    }

    public bool UsesRealGeometry => _real != null;

    public double IconSize { get; }

    public double FontSize { get; }

    /// <summary>块尺寸：真实几何时按桌面步长减 8，否则固定网格减 8。</summary>
    public (double W, double H) BlockSize => _real != null
        ? (Math.Max(_real.CellWidth - 8, 24), Math.Max(_real.CellHeight - 8, 24))
        : (_cellWidth - 8, _cellHeight - 8);

    /// <summary>
    ///     块左上角。真实几何时以桌面几何原点为基准归一化——
    ///     桌面坐标可能是负值（副屏在左）或很大（副屏在右），直接使用会让整块画布落在可视区外。
    /// </summary>
    public (double X, double Y) BlockPosition(int col, int row)
    {
        if (_real is { } g)
        {
            var r = g.CellRect(col, row);
            return (Pad + (r.X - g.OriginX), Pad + (r.Y - g.OriginY));
        }

        return (Pad + col * _cellWidth + 4, Pad + row * _cellHeight + 4);
    }

    /// <summary>内容尺寸（含留白），用于滚动区与适配缩放。</summary>
    public (double W, double H) ContentSize(int columns, int rows)
    {
        if (_real is { } g)
            return (Pad + columns * Math.Max(g.CellWidth, 1) + 16, Pad + rows * Math.Max(g.CellHeight, 1) + 16);

        return (columns * _cellWidth + 16, rows * _cellHeight + 16);
    }

    /// <summary>画布坐标 → 网格单元；越界返回 null。与 <see cref="BlockPosition" /> 使用同一归一化。</summary>
    public (int Col, int Row)? CellAt(double x, double y, int columns, int rows)
    {
        if (_real is { } g) return g.CellAt(x - Pad + g.OriginX, y - Pad + g.OriginY, columns, rows);

        var col = (int)Math.Floor((x - Pad) / _cellWidth);
        var row = (int)Math.Floor((y - Pad) / _cellHeight);
        if (col < 0 || col >= columns || row < 0 || row >= rows) return null;

        return (col, row);
    }

    /// <summary>适配视口缩放（1:1 上限由调用方决定是否使用）。</summary>
    public static double FitZoom(double viewportW, double viewportH, double contentW, double contentH)
    {
        if (viewportW <= 0 || viewportH <= 0) return 1;
        return ClampZoom(Math.Min(viewportW / Math.Max(contentW, 1), viewportH / Math.Max(contentH, 1)));
    }

    public static double ClampZoom(double zoom)
    {
        return Math.Min(Math.Max(zoom, MinZoom), MaxZoom);
    }
}
