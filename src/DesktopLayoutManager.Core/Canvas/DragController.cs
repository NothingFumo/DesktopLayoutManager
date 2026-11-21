namespace DesktopLayoutManager.Core.Canvas;

/// <summary>拖拽阶段：按下未超阈值（仍算点击）/ 正在拖动 / 空闲。</summary>
public enum DragPhase
{
    Idle,
    Pending,
    Dragging
}

/// <summary>松手结果：目标格为 null 表示落在网格外。</summary>
public sealed record DragOutcome(string Name, bool IsSwap, int? Column, int? Row);

/// <summary>
///     拖拽手势状态机：按下 → 越过阈值才开始拖动 → 松手吸附目标格。
///     Alt 决定「移动」还是「交换」（SwapDrag），阈值与命中规则与 UI 框架无关，
///     两个控件的真正差异只剩事件来源。
/// </summary>
public sealed class DragController
{
    /// <summary>进入拖动的位移阈值（像素）。</summary>
    public const double Threshold = 8;

    public DragPhase Phase { get; private set; } = DragPhase.Idle;

    public string? Name { get; private set; }

    public (double X, double Y) Start { get; private set; }

    /// <summary>按下：进入 Pending（尚未判定是点击还是拖拽）。</summary>
    public void Begin(string name, double x, double y)
    {
        Name = name;
        Start = (x, y);
        Phase = DragPhase.Pending;
    }

    /// <summary>移动：返回 true 表示本次刚越过阈值（调用方据此切换视觉跟手状态）。</summary>
    public bool Move(double x, double y)
    {
        if (Phase != DragPhase.Pending) return false;

        var dx = x - Start.X;
        var dy = y - Start.Y;
        if (Math.Sqrt(dx * dx + dy * dy) < Threshold) return false;

        Phase = DragPhase.Dragging;
        return true;
    }

    /// <summary>
    ///     松手：Pending 表示点击（返回 null 且 <see cref="WasClick" /> 为 true）；
    ///     Dragging 时按是否按 Alt 给出移动/交换结果。
    /// </summary>
    public DragOutcome? End(double x, double y, bool altHeld, CanvasGeometry geometry, int columns, int rows)
    {
        var name = Name;
        var phase = Phase;
        Reset();
        if (name == null) return null;
        if (phase != DragPhase.Dragging) return null;

        var cell = geometry.CellAt(x, y, columns, rows);
        return cell == null
            ? new DragOutcome(name, false, null, null)
            : new DragOutcome(name, altHeld, cell.Value.Col, cell.Value.Row);
    }

    /// <summary>本次手势是否只是点击（用于选中语义）。</summary>
    public bool WasClick { get; private set; }

    public void Cancel()
    {
        Reset();
    }

    private void Reset()
    {
        WasClick = Phase == DragPhase.Pending;
        Phase = DragPhase.Idle;
        Name = null;
    }
}
