using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace DesktopLayoutManager.App.Controls;

/// <summary>画布图标条目（网格单元坐标）。</summary>
public sealed record IconCanvasItem(string Name, int Column, int Row, ImageSource? Icon, bool IsMissing = false);

/// <summary>
/// 共享图标画布：按网格渲染图标图像 + 名称标签，
/// 支持拖拽到目标格（IconDropped）、双击行内改名（RenameRequested）、Ctrl+滚轮缩放、Fit 适配。
/// 快照页（拖拽写桌面）与字节编辑页（拖拽改坐标）共用。
/// </summary>
public sealed partial class IconCanvas : UserControl
{
    public const double CellWidth = 96;
    public const double CellHeight = 112;
    private const double MinZoom = 0.4;
    private const double MaxZoom = 3.0;

    private IReadOnlyList<IconCanvasItem>? _items;
    private Rectangle? _ghost;
    private string? _dragName;
    private double _zoomFactor = 1.0;

    /// <summary>拖拽完成：图标名 + 目标格（列/行）。</summary>
    public event Action<string, int, int>? IconDropped;

    /// <summary>行内改名完成：原名 + 新名。</summary>
    public event Action<string, string>? RenameRequested;

    public IconCanvas()
    {
        InitializeComponent();
    }

    public int GridColumns { get; set; } = 1;

    public int GridRows { get; set; } = 1;

    /// <summary>重新渲染（数据变更后调用）。</summary>
    public void Rebuild(IReadOnlyList<IconCanvasItem> items)
    {
        _items = items;
        Root.Children.Clear();
        _ghost = null;

        double width = Math.Max(GridColumns * CellWidth + 16, 400);
        double height = Math.Max(GridRows * CellHeight + 16, 300);
        Root.Width = width;
        Root.Height = height;

        // 网格底格
        for (int c = 0; c < GridColumns; c++)
        {
            for (int r = 0; r < GridRows; r++)
            {
                var cell = new Rectangle
                {
                    Width = CellWidth - 6,
                    Height = CellHeight - 6,
                    Stroke = new SolidColorBrush(Color.FromArgb(36, 128, 128, 128)),
                    StrokeThickness = 1,
                    RadiusX = 6,
                    RadiusY = 6
                };
                Canvas.SetLeft(cell, 8 + c * CellWidth + 3);
                Canvas.SetTop(cell, 8 + r * CellHeight + 3);
                Root.Children.Add(cell);
            }
        }

        // 图标块
        foreach (var item in items)
        {
            var block = BuildBlock(item);
            Canvas.SetLeft(block, 8 + item.Column * CellWidth + 4);
            Canvas.SetTop(block, 8 + item.Row * CellHeight + 4);
            Root.Children.Add(block);
        }
    }

    private Border BuildBlock(IconCanvasItem item)
    {
        var block = new Border
        {
            Width = CellWidth - 8,
            Height = CellHeight - 8,
            Background = new SolidColorBrush(item.IsMissing
                ? Color.FromArgb(40, 200, 60, 60)
                : Color.FromArgb(24, 0, 120, 212)),
            BorderBrush = new SolidColorBrush(item.IsMissing
                ? Color.FromArgb(200, 200, 60, 60)
                : Color.FromArgb(140, 0, 120, 212)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Tag = item.Name
        };
        ToolTipService.SetToolTip(block, item.IsMissing ? $"{item.Name}（桌面已缺失）" : item.Name);
        var panel = new StackPanel { Spacing = 2 };
        var image = new Image
        {
            Width = 40,
            Height = 40,
            Source = item.Icon,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var label = new TextBlock
        {
            Text = item.Name,
            FontSize = 11,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(2, 0, 2, 2)
        };
        panel.Children.Add(image);
        panel.Children.Add(label);
        block.Child = panel;

        block.PointerPressed += Block_PointerPressed;
        block.PointerMoved += Block_PointerMoved;
        block.PointerReleased += Block_PointerReleased;
        block.PointerCanceled += Block_PointerCanceled;
        block.DoubleTapped += Block_DoubleTapped;
        return block;
    }

    // ---------- 拖拽 ----------

    private void Block_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Border block)
        {
            return;
        }

        _dragName = block.Tag as string;
        var point = e.GetCurrentPoint(Root).Position;
        var ghost = new Rectangle
        {
            Width = CellWidth - 8,
            Height = CellHeight - 8,
            Fill = new SolidColorBrush(Color.FromArgb(90, 0, 120, 212)),
            RadiusX = 8,
            RadiusY = 8,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(ghost, point.X - ghost.Width / 2);
        Canvas.SetTop(ghost, point.Y - ghost.Height / 2);
        Root.Children.Add(ghost);
        _ghost = ghost;
        block.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void Block_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_ghost == null)
        {
            return;
        }

        var point = e.GetCurrentPoint(Root).Position;
        Canvas.SetLeft(_ghost, point.X - _ghost.Width / 2);
        Canvas.SetTop(_ghost, point.Y - _ghost.Height / 2);
    }

    private void Block_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_ghost != null && _dragName != null)
        {
            var point = e.GetCurrentPoint(Root).Position;
            var cell = CellAt(point.X, point.Y);
            if (cell != null)
            {
                IconDropped?.Invoke(_dragName, cell.Value.Col, cell.Value.Row);
            }
        }

        FinishDrag(sender);
    }

    private void Block_PointerCanceled(object sender, PointerRoutedEventArgs e) => FinishDrag(sender);

    private void FinishDrag(object sender)
    {
        if (sender is Border block)
        {
            block.ReleasePointerCaptures();
        }

        if (_ghost != null)
        {
            Root.Children.Remove(_ghost);
        }

        _ghost = null;
        _dragName = null;
    }

    private (int Col, int Row)? CellAt(double x, double y)
    {
        int col = (int)Math.Floor((x - 8) / CellWidth);
        int row = (int)Math.Floor((y - 8) / CellHeight);
        if (col < 0 || col >= GridColumns || row < 0 || row >= GridRows)
        {
            return null;
        }

        return (col, row);
    }

    // ---------- 行内改名 ----------

    private void Block_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (sender is not Border block || block.Tag is not string name)
        {
            return;
        }

        var editor = new TextBox
        {
            Text = name,
            Width = CellWidth - 20,
            FontSize = 11,
            Margin = new Thickness(2, 0, 2, 2)
        };
        block.Child = editor;
        editor.Focus(FocusState.Programmatic);
        editor.SelectAll();

        void Commit()
        {
            block.Child = null;
            var newName = editor.Text.Trim();
            if (!string.IsNullOrEmpty(newName) && !string.Equals(newName, name, StringComparison.Ordinal))
            {
                RenameRequested?.Invoke(name, newName);
            }
        }

        editor.KeyDown += (_, ke) =>
        {
            if (ke.Key == Windows.System.VirtualKey.Enter)
            {
                Commit();
            }
            else if (ke.Key == Windows.System.VirtualKey.Escape)
            {
                block.Child = null;
            }
        };
        editor.LostFocus += (_, _) =>
        {
            if (ReferenceEquals(block.Child, editor))
            {
                Commit();
            }
        };
        e.Handled = true;
    }

    // ---------- 缩放 ----------

    private void OnPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Control))
        {
            return; // 交给 ScrollViewer 滚动
        }

        double delta = e.GetCurrentPoint(this).Properties.MouseWheelDelta > 0 ? 1.1 : 1 / 1.1;
        ZoomFactor = _zoomFactor * delta;
        e.Handled = true;
    }

    /// <summary>当前缩放系数。</summary>
    public double ZoomFactor
    {
        get => _zoomFactor;
        set
        {
            _zoomFactor = Math.Clamp(value, MinZoom, MaxZoom);
            Zoom.ScaleX = _zoomFactor;
            Zoom.ScaleY = _zoomFactor;
        }
    }

    /// <summary>适配视口（在布局完成后调用）。</summary>
    public void FitToView()
    {
        double viewW = Scroller.ViewportWidth;
        double viewH = Scroller.ViewportHeight;
        double contentW = Math.Max(Root.Width, 1);
        double contentH = Math.Max(Root.Height, 1);
        if (viewW <= 0 || viewH <= 0)
        {
            return;
        }

        ZoomFactor = Math.Min(viewW / contentW, viewH / contentH);
    }

    /// <summary>清除（数据为空时）。</summary>
    public void Clear() => Root.Children.Clear();
}
