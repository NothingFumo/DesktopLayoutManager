using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using DesktopLayoutManager.Core.Services;
using Microsoft.UI;
using Windows.Foundation;
using Windows.System;
using Windows.UI;

namespace DesktopLayoutManager.App.Controls;

/// <summary>画布显示模式。</summary>
public enum IconCanvasMode
{
    /// <summary>常规：格 96x112、图标 40px（快照页）。</summary>
    Normal,

    /// <summary>紧凑：格 64x76、图标 32px（字节编辑页，大布局整图可见）。</summary>
    Compact
}

/// <summary>画布图标条目（DisplayName 用于显示，默认取 Name）。</summary>
public sealed record IconCanvasItem(string Name, int Column, int Row, ImageSource? Icon,
    bool IsMissing = false, bool IsDirty = false, bool OutOfSync = false, bool IsHidden = false,
    string? DisplayName = null);

/// <summary>
/// 共享图标画布（桌面原样操作）：
/// 拖拽移动（目标格高亮 + 幽灵跟随 + 边界自动滚动）、Alt+拖拽交换（IconSwapRequested）、
/// 点击选择、双击行内改名、拖拽仿 Windows 桌面（图标本体半透明跟手 + 边界自动滚动，
/// 松开吸附目标格，Alt+拖拽交换）、常规/紧凑显示模式、Ctrl+滚轮缩放、Fit 适配、
/// DirtyMarking 橙色高亮与桌面差异紫色标记。
/// </summary>
public sealed partial class IconCanvas : UserControl
{
    private const double NormalCellWidth = 96;
    private const double NormalCellHeight = 112;
    private const double CompactCellWidth = 64;
    private const double CompactCellHeight = 76;
    private const double MinZoom = 0.4;
    private const double MaxZoom = 3.0;
    private const double EdgeScrollMargin = 36;
    private const double EdgeScrollStep = 28;

    private IReadOnlyList<IconCanvasItem>? _items;
    private Border? _dragBlock;
    private string? _dragName;
    private Point _dragStart;
    private bool _dragging;
    private double _zoomFactor = 1.0;
    private IconCanvasMode _mode = IconCanvasMode.Normal;

    /// <summary>拖拽移动完成：图标名 + 目标格（列/行）。</summary>
    public event Action<string, int, int>? IconDropped;

    /// <summary>Alt+拖拽交换完成：图标名 + 目标格（列/行）。</summary>
    public event Action<string, int, int>? IconSwapRequested;

    /// <summary>选中变化：图标名（取消为 null）。</summary>
    public event Action<string?>? SelectionChanged;

    /// <summary>行内改名完成：原名 + 新名。</summary>
    public event Action<string, string>? RenameRequested;

    /// <summary>是否允许双击行内改名（快照页无写回能力，设为 false 禁用入口）。</summary>
    public bool AllowRename { get; set; } = true;

    public IconCanvas()
    {
        InitializeComponent();
    }

    public int GridColumns { get; set; } = 1;

    public int GridRows { get; set; } = 1;


    /// <summary>当前选中的图标名。</summary>
    public string? SelectedName { get; private set; }

    /// <summary>编程式选中（列表/hex 联动）。</summary>
    public void SelectItem(string? name)
    {
        if (string.Equals(SelectedName, name, StringComparison.Ordinal))
        {
            return;
        }

        SelectedName = name;
        if (_items != null)
        {
            Rebuild(_items);
        }

        SelectionChanged?.Invoke(name);
    }

    /// <summary>
    /// 真实几何（当前桌面 ListView 推导）：非空时图标按真实像素步长/原点放置，
    /// 画布布局与桌面等比例（字节编辑页与桌面一致）。空时回退 Mode 网格。
    /// </summary>
    public LayoutGeometry? RealGeometry { get; set; }

    /// <summary>显示模式（决定格与图标尺寸）。</summary>
    public IconCanvasMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value)
            {
                return;
            }

            _mode = value;
            if (_items != null)
            {
                Rebuild(_items);
            }
        }
    }

    private double CellWidth => _mode == IconCanvasMode.Compact ? CompactCellWidth : NormalCellWidth;
    private double CellHeight => _mode == IconCanvasMode.Compact ? CompactCellHeight : NormalCellHeight;
    private double IconSize => UseRealGeometry ? 40 : (_mode == IconCanvasMode.Compact ? 32 : 40);

    private bool UseRealGeometry => RealGeometry != null;

    /// <summary>图标块在画布上的位置（真实几何时按像素原点+步长；否则按网格）。</summary>
    private (double X, double Y) BlockPosition(int col, int row)
    {
        if (RealGeometry is { } g)
        {
            var r = g.CellRect(col, row);
            return (8 + r.X, 8 + r.Y);
        }

        return (8 + col * CellWidth + 4, 8 + row * CellHeight + 4);
    }

    private (double W, double H) BlockSize => RealGeometry != null
        ? (Math.Max(RealGeometry.CellWidth - 8, 24), Math.Max(RealGeometry.CellHeight - 8, 24))
        : (CellWidth - 8, CellHeight - 8);

    private double BlockFontSize => UseRealGeometry ? 11 : (_mode == IconCanvasMode.Compact ? 9 : 11);

    /// <summary>重新渲染（数据变更后调用）。</summary>
    public void Rebuild(IReadOnlyList<IconCanvasItem> items)
    {
        _items = items;
        Root.Children.Clear();
        _dragBlock = null;

        double contentW = UseRealGeometry
            ? 8 + GridColumns * Math.Max(RealGeometry!.CellWidth, 1) + 16
            : GridColumns * CellWidth + 16;
        double contentH = UseRealGeometry
            ? 8 + GridRows * Math.Max(RealGeometry!.CellHeight, 1) + 16
            : GridRows * CellHeight + 16;
        Root.Width = Math.Max(contentW, 400);
        Root.Height = Math.Max(contentH, 300);

        // 网格底格
        for (int c = 0; c < GridColumns; c++)
        {
            for (int r = 0; r < GridRows; r++)
            {
                var (bx, by) = BlockPosition(c, r);
                var (bw, bh) = BlockSize;
                var cell = new Rectangle
                {
                    Width = bw,
                    Height = bh,
                    Stroke = new SolidColorBrush(Color.FromArgb(36, 128, 128, 128)),
                    StrokeThickness = 1,
                    RadiusX = 6,
                    RadiusY = 6
                };
                Canvas.SetLeft(cell, bx);
                Canvas.SetTop(cell, by);
                Root.Children.Add(cell);
            }
        }

        // 图标块
        foreach (var item in items)
        {
            var block = BuildBlock(item);
            var (bx, by) = BlockPosition(item.Column, item.Row);
            Canvas.SetLeft(block, bx);
            Canvas.SetTop(block, by);
            Root.Children.Add(block);
        }
    }

    private Border BuildBlock(IconCanvasItem item)
    {
        bool selected = string.Equals(item.Name, SelectedName, StringComparison.Ordinal);
        var (bw, bh) = BlockSize;
        var block = new Border
        {
            Width = bw,
            Height = bh,
            Background = new SolidColorBrush(BackgroundColor(item, selected)),
            BorderBrush = new SolidColorBrush(BorderColor(item, selected)),
            BorderThickness = new Thickness(selected ? 2 : 1),
            CornerRadius = new CornerRadius(8),
            Tag = item.Name
        };
        string tip = item.IsMissing
            ? $"{item.Name}（桌面已缺失）"
            : item.IsHidden
                ? $"{item.Name}（已隐藏：attrib +h；应用布局时跳过）"
                : item.OutOfSync
                    ? $"{item.Name}（已编辑，尚未应用到桌面；位置与桌面不同）"
                    : item.Name;
        ToolTipService.SetToolTip(block, tip);
        if (item.IsHidden)
        {
            block.Opacity = 0.55; // 隐藏图标：半透明 + 角标
        }

        // 桌面样式：图标居中，名字底部（Grid 双行，图标行垂直居中）
        var panel = new Grid();
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var image = new Image
        {
            Width = IconSize,
            Height = IconSize,
            Source = item.Icon,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var label = new TextBlock
        {
            Text = item.DisplayName ?? item.Name,
            FontSize = BlockFontSize,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(2, 0, 2, 2),
            VerticalAlignment = VerticalAlignment.Bottom
        };
        Grid.SetRow(image, 0);
        Grid.SetRow(label, 1);
        panel.Children.Add(image);
        panel.Children.Add(label);
        block.Child = panel;

        if (item.IsHidden)
        {
            var badge = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(220, 90, 90, 90)),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(4, 1, 4, 1),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 2, 2, 0),
                Child = new TextBlock { Text = "隐", FontSize = 9, Foreground = new SolidColorBrush(Colors.White) }
            };
            panel.Children.Add(badge);
        }

        block.PointerPressed += Block_PointerPressed;
        block.PointerMoved += Block_PointerMoved;
        block.PointerReleased += Block_PointerReleased;
        block.PointerCanceled += Block_PointerCanceled;
        block.DoubleTapped += Block_DoubleTapped;
        return block;
    }

    private static Color BackgroundColor(IconCanvasItem item, bool selected)
    {
        if (selected)
        {
            return Color.FromArgb(64, 0, 120, 212);
        }

        if (item.IsHidden)
        {
            return Color.FromArgb(40, 128, 128, 128); // 隐藏：灰色
        }

        if (item.IsDirty)
        {
            return Color.FromArgb(48, 200, 130, 0);
        }

        if (item.IsMissing)
        {
            return Color.FromArgb(40, 200, 60, 60);
        }

        return item.OutOfSync
            ? Color.FromArgb(44, 140, 90, 210)
            : Color.FromArgb(24, 0, 120, 212);
    }

    private static Color BorderColor(IconCanvasItem item, bool selected)
    {
        if (selected)
        {
            return Color.FromArgb(255, 0, 120, 212);
        }

        if (item.IsHidden)
        {
            return Color.FromArgb(200, 150, 150, 150);
        }

        if (item.IsDirty)
        {
            return Color.FromArgb(220, 200, 130, 0);
        }

        if (item.IsMissing)
        {
            return Color.FromArgb(200, 200, 60, 60);
        }

        return item.OutOfSync
            ? Color.FromArgb(220, 140, 90, 210)
            : Color.FromArgb(140, 0, 120, 212);
    }

    // ---------- 拖拽（仿 Windows 桌面：图标本体半透明跟手，松开吸附目标格）----------

    private void Block_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Border block || e.GetCurrentPoint(this).Properties.IsLeftButtonPressed == false)
        {
            return;
        }

        _dragName = block.Tag as string;
        _dragStart = e.GetCurrentPoint(Root).Position;
        _dragging = false;
        _dragBlock = block;

        block.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void Block_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_dragBlock == null || _dragName == null)
        {
            return;
        }

        var point = e.GetCurrentPoint(Root).Position;
        double distance = Math.Sqrt(Math.Pow(point.X - _dragStart.X, 2) + Math.Pow(point.Y - _dragStart.Y, 2));

        // 超过阈值进入拖拽：图标本体半透明并跟随指针（Windows 桌面效果）
        if (!_dragging)
        {
            if (distance < 8)
            {
                return;
            }

            _dragging = true;
            _dragBlock.Opacity = 0.55;
            Canvas.SetZIndex(_dragBlock, 100);
        }

        Canvas.SetLeft(_dragBlock, point.X - _dragBlock.Width / 2);
        Canvas.SetTop(_dragBlock, point.Y - _dragBlock.Height / 2);

        // 边界自动滚动（仿 Windows 桌面边缘滚动）
        var viewPos = e.GetCurrentPoint(Scroller).Position;
        double offsetX = Scroller.HorizontalOffset, offsetY = Scroller.VerticalOffset;
        if (viewPos.X < EdgeScrollMargin)
        {
            offsetX -= EdgeScrollStep;
        }
        else if (viewPos.X > Scroller.ViewportWidth - EdgeScrollMargin)
        {
            offsetX += EdgeScrollStep;
        }

        if (viewPos.Y < EdgeScrollMargin)
        {
            offsetY -= EdgeScrollStep;
        }
        else if (viewPos.Y > Scroller.ViewportHeight - EdgeScrollMargin)
        {
            offsetY += EdgeScrollStep;
        }

        if (offsetX != Scroller.HorizontalOffset || offsetY != Scroller.VerticalOffset)
        {
            Scroller.ChangeView(offsetX, offsetY, null, disableAnimation: true);
        }
    }

    private void Block_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_dragName != null)
        {
            if (_dragging)
            {
                // 拖拽：松开吸附目标格（未命中格则页面刷新后回原位）
                var point = e.GetCurrentPoint(Root).Position;
                var cell = CellAt(point.X, point.Y);
                if (cell != null)
                {
                    bool alt = e.KeyModifiers.HasFlag(VirtualKeyModifiers.Menu);
                    if (alt)
                    {
                        IconSwapRequested?.Invoke(_dragName, cell.Value.Col, cell.Value.Row);
                    }
                    else
                    {
                        IconDropped?.Invoke(_dragName, cell.Value.Col, cell.Value.Row);
                    }
                }
            }
            else
            {
                // 点击：选中（此时手势已结束，Rebuild 安全）
                Select(_dragName);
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

        if (_dragBlock != null)
        {
            _dragBlock.Opacity = 1.0;
            Canvas.SetZIndex(_dragBlock, 0);
        }

        _dragBlock = null;
        _dragName = null;
        _dragging = false;
    }

    private (int Col, int Row)? CellAt(double x, double y)
    {
        if (RealGeometry is { } g)
        {
            return g.CellAt(x - 8, y - 8, GridColumns, GridRows);
        }

        int col = (int)Math.Floor((x - 8) / CellWidth);
        int row = (int)Math.Floor((y - 8) / CellHeight);
        if (col < 0 || col >= GridColumns || row < 0 || row >= GridRows)
        {
            return null;
        }

        return (col, row);
    }

    // ---------- 选择 ----------

    private void Select(string name) => SelectItem(name);

    // ---------- 行内改名 ----------

    private void Block_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (!AllowRename)
        {
            return;
        }

        if (sender is not Border block || block.Tag is not string name)
        {
            return;
        }

        var editor = new TextBox
        {
            Text = name,
            Width = BlockSize.W - 20,
            FontSize = BlockFontSize,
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
            if (ke.Key == VirtualKey.Enter)
            {
                Commit();
            }
            else if (ke.Key == VirtualKey.Escape)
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
        if (!e.KeyModifiers.HasFlag(VirtualKeyModifiers.Control))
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
    public void Clear()
    {
        _items = null;
        SelectedName = null;
        Root.Children.Clear();
    }
}
