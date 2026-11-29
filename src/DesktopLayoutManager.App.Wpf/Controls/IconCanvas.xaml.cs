using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using DesktopLayoutManager.Core.Canvas;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.App.Wpf.Controls;

/// <summary>画布显示模式。</summary>
public enum IconCanvasMode
{
    Normal,
    Compact
}

/// <summary>画布图标条目。</summary>
public sealed record IconCanvasItem(string Name, int Column, int Row, ImageSource? Icon,
    bool IsMissing = false, bool IsDirty = false, bool OutOfSync = false, bool IsHidden = false,
    string? DisplayName = null);

/// <summary>共享图标画布（WPF 版）：块渲染 + 拖拽移动/交换 + 缩放 + 双击改名。</summary>
public partial class IconCanvas : UserControl
{
    private IReadOnlyList<IconCanvasItem>? _items;
    private Border? _dragBlock;
    private readonly DragController _drag = new();

    /// <summary>只读模式下按下的图标名：松手按点击处理（选中），不进入拖拽。</summary>
    private string? _selectOnly;
    private double _zoomFactor = 1.0;
    private IconCanvasMode _mode = IconCanvasMode.Normal;

    public event Action<string, int, int>? IconDropped;
    public event Action<string, int, int>? IconSwapRequested;
    public event Action<string?>? SelectionChanged;
    public event Action<string, string>? RenameRequested;

    /// <summary>是否允许双击行内改名（快照页无写回能力，设为 false 禁用）。</summary>
    public bool AllowRename { get; set; } = true;

    /// <summary>
    ///     是否允许拖拽。快照页设为 false 时预览只读：
    ///     拖拽不会改桌面，仅点击选中；按住 Ctrl 可临时放行。
    /// </summary>
    public bool AllowDrag { get; set; } = true;

    public IconCanvas()
    {
        InitializeComponent();
    }

    public int GridColumns { get; set; } = 1;
    public int GridRows { get; set; } = 1;

    public string? SelectedName { get; private set; }

    public LayoutGeometry? RealGeometry { get; set; }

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

    public double ZoomFactor
    {
        get => _zoomFactor;
        set
        {
            _zoomFactor = CanvasGeometry.ClampZoom(value);
            ApplyZoom();
        }
    }

    /// <summary>几何/尺寸规则唯一定义处（Core）。</summary>
    private CanvasGeometry Geometry => new(RealGeometry,
        _mode == IconCanvasMode.Compact ? CanvasDensity.Compact : CanvasDensity.Normal);

    private bool UseRealGeometry => RealGeometry != null;

    private void ApplyZoom()
    {
        var scale = new ScaleTransform(_zoomFactor, _zoomFactor);
        Root.LayoutTransform = scale;
        Root.Width = _contentWidth;
        Root.Height = _contentHeight;
    }

    private double _contentWidth;
    private double _contentHeight;

    private (double X, double Y) BlockPosition(int col, int row) => Geometry.BlockPosition(col, row);

    private (double W, double H) BlockSize => Geometry.BlockSize;

    private double BlockFontSize => Geometry.FontSize;

    /// <summary>重新渲染。</summary>
    public void Rebuild(IReadOnlyList<IconCanvasItem> items)
    {
        _items = items;
        Root.Children.Clear();
        _dragBlock = null;

        (_contentWidth, _contentHeight) = Geometry.ContentSize(GridColumns, GridRows);
        Root.Width = Math.Max(_contentWidth, 400);
        Root.Height = Math.Max(_contentHeight, 300);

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
                    Stroke = new SolidColorBrush(ToColor(BlockPalette.GridCellStroke)),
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

        ApplyZoom();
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
            Tag = item.Name,
            ToolTip = item.IsMissing
                ? $"{item.Name}（桌面已缺失）"
                : item.IsHidden
                    ? $"{item.Name}（已隐藏：attrib +h；应用布局时跳过）"
                    : item.OutOfSync
                        ? $"{item.Name}（已编辑，尚未应用到桌面；位置与桌面不同）"
                        : item.Name
        };
        if (item.IsHidden)
        {
            block.Opacity = 0.55;
        }

        var panel = new Grid();
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var image = new System.Windows.Controls.Image
        {
            Width = Geometry.IconSize,
            Height = Geometry.IconSize,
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
            MaxWidth = bw - 4,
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
                Child = new TextBlock { Text = "隐", FontSize = 9, Foreground = Brushes.White }
            };
            panel.Children.Add(badge);
        }

        block.MouseLeftButtonDown += Block_MouseLeftButtonDown;
        block.MouseMove += Block_MouseMove;
        block.MouseLeftButtonUp += Block_MouseLeftButtonUp;
        block.AddHandler(Mouse.MouseDownEvent, new MouseButtonEventHandler(Block_MouseDoubleClick), true);
        return block;
    }

    private static Color BackgroundColor(IconCanvasItem item, bool selected)
    {
        return ToColor(BlockPalette.Background(selected, item.IsHidden, item.IsDirty, item.IsMissing, item.OutOfSync));
    }

    private static Color ToColor(DesktopLayoutManager.Core.Model.Argb c) => Color.FromArgb(c.A, c.R, c.G, c.B);

    private static Color BorderColor(IconCanvasItem item, bool selected)
    {
        return ToColor(BlockPalette.Border(selected, item.IsHidden, item.IsDirty, item.IsMissing, item.OutOfSync));
    }

    // ---------- 拖拽 ----------

    private void Block_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border block || block.Tag is not string name)
        {
            return;
        }

        if (!AllowDrag && !Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            _selectOnly = name; // 只读预览：按下只记名字，松手当点击
            block.CaptureMouse();
            e.Handled = true;
            return;
        }

        var pos = e.GetPosition(Root);
        _drag.Begin(name, pos.X, pos.Y);
        block.CaptureMouse();
        e.Handled = true;
    }

    private void Block_MouseMove(object sender, MouseEventArgs e)
    {
        if (_drag.Phase == DragPhase.Idle || sender is not Border block)
        {
            return;
        }

        var pos = e.GetPosition(Root);
        if (_drag.Phase == DragPhase.Pending && !_drag.Move(pos.X, pos.Y))
        {
            return;
        }

        Canvas.SetLeft(block, pos.X - block.ActualWidth / 2);
        Canvas.SetTop(block, pos.Y - block.ActualHeight / 2);
        block.Opacity = 0.7; // 幽灵跟随
        block.Cursor = Cursors.Hand;
        e.Handled = true;
    }

    private void Block_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_selectOnly is { } only)
        {
            _selectOnly = null;
            if (sender is Border b) b.ReleaseMouseCapture();
            SelectedName = only;
            if (_items != null) Rebuild(_items);
            SelectionChanged?.Invoke(only);
            e.Handled = true;
            return;
        }

        if (_drag.Phase == DragPhase.Idle || sender is not Border block)
        {
            return;
        }

        var pos = e.GetPosition(Root);
        var alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
        var outcome = _drag.End(pos.X, pos.Y, alt, Geometry, GridColumns, GridRows);
        var wasClick = _drag.WasClick;

        block.ReleaseMouseCapture();
        block.Opacity = 1.0;

        if (outcome is { Column: { } col, Row: { } row })
        {
            if (outcome.IsSwap) IconSwapRequested?.Invoke(outcome.Name, col, row);
            else IconDropped?.Invoke(outcome.Name, col, row);
        }
        else if (wasClick && outcome?.Name is { } clicked)
        {
            SelectedName = clicked; // 点击 = 选中
            if (_items != null) Rebuild(_items);
            SelectionChanged?.Invoke(clicked);
        }
        else if (_items != null)
        {
            Rebuild(_items); // 落在网格外：回原位
        }

        e.Handled = true;
    }

    private (int Col, int Row)? HitTestCell(double x, double y) => Geometry.CellAt(x, y, GridColumns, GridRows);

    // ---------- 双击改名 ----------

    private void Block_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount < 2)
        {
            return;
        }

        if (!AllowRename || sender is not Border block || block.Tag is not string name)
        {
            return;
        }

        var panel = block.Child as Grid;
        if (panel?.Children.Count < 2)
        {
            return;
        }

        var label = panel.Children[1] as TextBlock;
        if (label == null)
        {
            return;
        }

        var box = new TextBox
        {
            Text = label.Text,
            FontSize = BlockFontSize,
            Width = Math.Max(block.ActualWidth - 8, 60),
            MaxLength = 120
        };
        Grid.SetRow(box, 1);
        panel.Children[1] = box;
        box.Focus();
        box.SelectAll();
        box.LostFocus += (_, _) =>
        {
            panel.Children[1] = label;
            if (box.Text.Trim().Length > 0 && box.Text != label.Text)
            {
                RenameRequested?.Invoke(name, box.Text.Trim());
            }
        };
        box.KeyDown += (_, ke) =>
        {
            if (ke.Key == Key.Enter)
            {
                panel.Children[1] = label;
                if (box.Text.Trim().Length > 0 && box.Text != label.Text)
                {
                    RenameRequested?.Invoke(name, box.Text.Trim());
                }
            }
            else if (ke.Key == Key.Escape)
            {
                panel.Children[1] = label;
            }
        };
        e.Handled = true;
    }

    // ---------- 缩放 ----------

    private void Scroller_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            double factor = e.Delta > 0 ? 1.1 : 1 / 1.1;
            ZoomFactor *= factor;
            e.Handled = true;
        }
    }

    /// <summary>适配窗口（缩小至整图可见）。</summary>
    public void FitToView()
    {
        double vw = Scroller.ViewportWidth;
        double vh = Scroller.ViewportHeight;
        if (vw <= 0 || vh <= 0 || _contentWidth <= 0 || _contentHeight <= 0)
        {
            return;
        }

        ZoomFactor = CanvasGeometry.FitZoom(vw, vh, _contentWidth, _contentHeight);
    }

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

    /// <summary>清除（数据为空时）。</summary>
    public void Clear()
    {
        _items = null;
        SelectedName = null;
        Root.Children.Clear();
    }

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // 空白处点击取消选中
        if (e.OriginalSource == Root)
        {
            SelectedName = null;
            if (_items != null)
            {
                Rebuild(_items);
            }

            SelectionChanged?.Invoke(null);
        }
    }
}
