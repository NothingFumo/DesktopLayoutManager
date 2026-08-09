using DesktopLayoutManager.Core.Model;

namespace DesktopLayoutManager.Core.Services;

/// <summary>布局预览的几何参数（由快照像素位置推导的网格坐标系）。</summary>
public sealed record LayoutGeometry(double OriginX, double OriginY, double CellWidth, double CellHeight)
{
    public CanvasRect CellRect(int col, int row) => new(
        OriginX + col * CellWidth,
        OriginY + row * CellHeight,
        CellWidth,
        CellHeight);

    /// <summary>画布坐标 → 网格单元；越界返回 null。</summary>
    public (int Col, int Row)? CellAt(double x, double y, int gridCols, int gridRows)
    {
        if (CellWidth <= 0 || CellHeight <= 0)
        {
            return null;
        }

        int col = (int)Math.Floor((x - OriginX) / CellWidth);
        int row = (int)Math.Floor((y - OriginY) / CellHeight);
        if (col < 0 || col >= gridCols || row < 0 || row >= gridRows)
        {
            return null;
        }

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
        var xs = layout.Icons.Select(i => (double)i.PositionX).Distinct().OrderBy(v => v).ToList();
        var ys = layout.Icons.Select(i => (double)i.PositionY).Distinct().OrderBy(v => v).ToList();
        double originX = xs.Count > 0 ? xs[0] : 0;
        double originY = ys.Count > 0 ? ys[0] : 0;
        double cellW = MedianStep(xs);
        double cellH = MedianStep(ys);
        return new LayoutGeometry(originX, originY, cellW, cellH);
    }

    private static double MedianStep(IReadOnlyList<double> sorted)
    {
        if (sorted.Count < 2)
        {
            return 1;
        }

        var steps = new List<double>(sorted.Count - 1);
        for (int i = 1; i < sorted.Count; i++)
        {
            steps.Add(sorted[i] - sorted[i - 1]);
        }

        steps.Sort();
        return steps[steps.Count / 2];
    }
}
