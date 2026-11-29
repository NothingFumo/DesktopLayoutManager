using DesktopLayoutManager.Core.Canvas;
using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.Tests;

/// <summary>画布几何与拖拽语义：两个 UI 控件共用的那部分必须能脱离框架测试。</summary>
public class CanvasModuleTests
{
    private static CanvasGeometry Real()
    {
        return new CanvasGeometry(new LayoutGeometry(20, 30, 95, 111));
    }

    [Fact]
    public void 真实几何_块位置等于留白加原点加步长()
    {
        var g = Real();

        // 归一化：原点 (20,30) 不参与块定位，块总从画布左上留白开始
        Assert.Equal((8.0, 8.0), g.BlockPosition(0, 0));
        Assert.Equal((8.0 + 95, 8.0 + 111), g.BlockPosition(1, 1));
        Assert.Equal((95.0 - 8, 111.0 - 8), g.BlockSize);
    }

    [Fact]
    public void 副屏坐标_块仍从画布左上开始()
    {
        // 实测场景：桌面图标位于右侧副屏，X = 1943..3653
        var g = new CanvasGeometry(new LayoutGeometry(1943, 2, 95, 111));

        Assert.Equal((8.0, 8.0), g.BlockPosition(0, 0));
        Assert.Equal((8.0 + 95 * 18, 8.0), g.BlockPosition(18, 0));

        // 内容尺寸只与网格数相关，块不会落在内容之外
        var (w, h) = g.ContentSize(19, 9);
        Assert.True(g.BlockPosition(18, 8).X + g.BlockSize.W <= w);
        Assert.True(g.BlockPosition(18, 8).Y + g.BlockSize.H <= h);

        // 命中测试与渲染使用同一归一化
        Assert.Equal((0, 0), g.CellAt(9, 9, 19, 9));
        Assert.Equal((1, 1), g.CellAt(9 + 95, 9 + 111, 19, 9));
    }

    [Fact]
    public void 固定网格_紧凑模式用64x76块()
    {
        var g = new CanvasGeometry(null, CanvasDensity.Compact);

        Assert.Equal((56.0, 68.0), g.BlockSize);
        Assert.Equal((8.0 + 4, 8.0 + 4), g.BlockPosition(0, 0));
        Assert.Equal(32, g.IconSize);
    }

    [Fact]
    public void 命中格_留白内为空_边界外为空()
    {
        var g = Real();

        Assert.Null(g.CellAt(0, 0, 5, 5)); // 落在 8px 留白里

        var (bx, by) = g.BlockPosition(0, 0);
        Assert.Equal((0, 0), g.CellAt(bx + 1, by + 1, 5, 5));

        var (cx, cy) = g.BlockPosition(1, 0);
        Assert.Equal((1, 0), g.CellAt(cx + 1, cy + 1, 5, 5));

        var (ox, oy) = g.BlockPosition(5, 0);
        Assert.Null(g.CellAt(ox + 1, oy + 1, 5, 5)); // 列越界
    }

    [Fact]
    public void 适配缩放_受最小最大限制()
    {
        Assert.Equal(0.4, CanvasGeometry.FitZoom(10, 10, 1000, 1000));
        Assert.Equal(3.0, CanvasGeometry.FitZoom(1000, 1000, 10, 10));
        Assert.Equal(1.0, CanvasGeometry.FitZoom(0, 0, 100, 100));
    }

    [Fact]
    public void 拖拽_未过阈值算点击()
    {
        var drag = new DragController();
        var g = Real();
        drag.Begin("A", 10, 10);
        Assert.False(drag.Move(13, 13));

        var outcome = drag.End(13, 13, false, g, 5, 5);

        Assert.Null(outcome);
        Assert.True(drag.WasClick);
        Assert.Equal(DragPhase.Idle, drag.Phase);
    }

    [Fact]
    public void 拖拽_过阈值后松手吸附目标格()
    {
        var drag = new DragController();
        var g = Real();
        drag.Begin("A", 10, 10);
        Assert.True(drag.Move(10, 25));

        var (bx, by) = g.BlockPosition(1, 1);
        var outcome = drag.End(bx + 2, by + 2, false, g, 5, 5);

        Assert.NotNull(outcome);
        Assert.Equal(("A", false, 1, 1), (outcome!.Name, outcome.IsSwap, outcome.Column, outcome.Row));
        Assert.False(drag.WasClick);
    }

    [Fact]
    public void 拖拽_Alt为交换_网格外无目标()
    {
        var drag = new DragController();
        var g = Real();

        var (bx, by) = g.BlockPosition(0, 0);

        drag.Begin("A", 10, 10);
        drag.Move(40, 40);
        var swap = drag.End(bx + 2, by + 2, true, g, 5, 5);
        Assert.True(swap!.IsSwap);

        drag.Begin("B", 10, 10);
        drag.Move(40, 40);
        var outside = drag.End(bx + 95 * 9, by + 2, false, g, 5, 5);
        Assert.Null(outside!.Column);
    }

    [Fact]
    public void 取消_回到空闲且不算点击()
    {
        var drag = new DragController();
        drag.Begin("A", 0, 0);
        drag.Move(20, 20);
        drag.Cancel();

        Assert.Equal(DragPhase.Idle, drag.Phase);
        Assert.Null(drag.Name);
    }

    [Fact]
    public void 配色_优先级选中高于其余()
    {
        var selected = BlockPalette.Background(true, true, true, true, true);
        Assert.Equal(new Argb(64, 0, 120, 212), selected);

        var hidden = BlockPalette.Background(false, true, true, true, true);
        Assert.Equal(new Argb(40, 128, 128, 128), hidden);

        var dirty = BlockPalette.Border(false, false, true, true, true);
        Assert.Equal(new Argb(220, 200, 130, 0), dirty);
    }
}
