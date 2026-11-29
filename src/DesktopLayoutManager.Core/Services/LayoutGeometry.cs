using DesktopLayoutManager.Core.Interop;
using DesktopLayoutManager.Core.Model;

namespace DesktopLayoutManager.Core.Services;

/// <summary>布局预览的几何参数（由快照像素位置推导的网格坐标系）。</summary>
public sealed record LayoutGeometry(double OriginX, double OriginY, double CellWidth, double CellHeight)
{
    public CanvasRect CellRect(int col, int row)
    {
        return new CanvasRect(
            OriginX + col * CellWidth,
            OriginY + row * CellHeight,
            CellWidth,
            CellHeight);
    }

    /// <summary>画布坐标 → 网格单元；越界返回 null。</summary>
    public (int Col, int Row)? CellAt(double x, double y, int gridCols, int gridRows)
    {
        if (CellWidth <= 0 || CellHeight <= 0) return null;

        var col = (int)Math.Floor((x - OriginX) / CellWidth);
        var row = (int)Math.Floor((y - OriginY) / CellHeight);
        if (col < 0 || col >= gridCols || row < 0 || row >= gridRows) return null;

        return (col, row);
    }
}

/// <summary>双精度画布矩形。</summary>
public readonly record struct CanvasRect(double X, double Y, double Width, double Height);

/// <summary>由快照图标像素位置推导网格几何：原点是唯一位置最小值，格宽/格高取相邻唯一坐标间距的中位数。</summary>
public static class LayoutGeometryCalculator
{
    public static LayoutGeometry Calculate(Layout layout)
    {
        return FromPositions(layout.Icons.Select(i => (double)i.PositionX).ToList(),
            layout.Icons.Select(i => (double)i.PositionY).ToList());
    }

    /// <summary>由实时桌面图标推导几何（当前 ListView 的唯一坐标中位步长），用于字节编辑画布与桌面等比例。</summary>
    public static LayoutGeometry FromIcons(IReadOnlyList<DesktopIcon> icons)
    {
        return FromPositions(icons.Select(i => (double)i.X).ToList(),
            icons.Select(i => (double)i.Y).ToList());
    }

    /// <summary>同上，输入为桌面图标句柄（seam 读取结果）。</summary>
    public static LayoutGeometry FromHandles(IReadOnlyList<DesktopIconHandle> icons)
    {
        return FromPositions(icons.Select(i => (double)i.X).ToList(),
            icons.Select(i => (double)i.Y).ToList());
    }

    private static LayoutGeometry FromPositions(List<double> xs, List<double> ys)
    {
        var distinctX = xs.Distinct().OrderBy(v => v).ToList();
        var distinctY = ys.Distinct().OrderBy(v => v).ToList();
        var originX = distinctX.Count > 0 ? distinctX[0] : 0;
        var originY = distinctY.Count > 0 ? distinctY[0] : 0;
        var cellW = MedianStep(distinctX);
        var cellH = MedianStep(distinctY);
        return new LayoutGeometry(originX, originY, cellW, cellH);
    }

    private static double MedianStep(IReadOnlyList<double> sorted)
    {
        if (sorted.Count < 2) return 1;

        var steps = new List<double>(sorted.Count - 1);
        for (var i = 1; i < sorted.Count; i++) steps.Add(sorted[i] - sorted[i - 1]);

        steps.Sort();
        return steps[steps.Count / 2];
    }
}