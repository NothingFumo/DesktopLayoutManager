using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace DesktopLayoutManager.App.Wpf.Controls;

/// <summary>
///     TextBox 占位提示（WPF 没有 PlaceholderText）：文本为空时在 Adorner 层绘制弱化文字，
///     不改变控件模板，因此不影响 ModernWpf 的 Fluent 输入框样式。
/// </summary>
public static class TextBoxPlaceholder
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(TextBoxPlaceholder), new PropertyMetadata(null, OnTextPropertyChanged));

    private static readonly DependencyProperty AdornerProperty = DependencyProperty.RegisterAttached(
        "Adorner", typeof(PlaceholderAdorner), typeof(TextBoxPlaceholder));

    public static void SetText(DependencyObject element, string value) => element.SetValue(TextProperty, value);

    public static string GetText(DependencyObject element) => (string)element.GetValue(TextProperty);

    private static void OnTextPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box)
        {
            return;
        }

        box.Loaded -= OnLoaded;
        box.Loaded += OnLoaded;
        box.Unloaded -= OnUnloaded;
        box.Unloaded += OnUnloaded;
        if (box.IsLoaded)
        {
            Attach(box);
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box)
        {
            Attach(box);
        }
    }

    private static void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box)
        {
            Detach(box);
        }
    }

    private static void Attach(TextBox box)
    {
        if (string.IsNullOrEmpty(GetText(box)) || box.GetValue(AdornerProperty) is PlaceholderAdorner)
        {
            return;
        }

        var layer = AdornerLayer.GetAdornerLayer(box);
        if (layer == null)
        {
            return;
        }

        var adorner = new PlaceholderAdorner(box);
        layer.Add(adorner);
        box.SetValue(AdornerProperty, adorner);
        box.TextChanged += OnTextChanged;
        adorner.UpdateVisibility();
    }

    private static void Detach(TextBox box)
    {
        box.TextChanged -= OnTextChanged;
        if (box.GetValue(AdornerProperty) is PlaceholderAdorner adorner)
        {
            AdornerLayer.GetAdornerLayer(box)?.Remove(adorner);
            box.ClearValue(AdornerProperty);
        }
    }

    private static void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox box && box.GetValue(AdornerProperty) is PlaceholderAdorner adorner)
        {
            adorner.UpdateVisibility();
        }
    }

    private sealed class PlaceholderAdorner : Adorner
    {
        private readonly TextBox _box;
        private readonly TextBlock _text;

        public PlaceholderAdorner(TextBox box) : base(box)
        {
            _box = box;
            _text = new TextBlock
            {
                Text = GetText(box),
                IsHitTestVisible = false,
                FontSize = box.FontSize,
                FontFamily = box.FontFamily,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(2, 0, 2, 0)
            };
            _text.SetResourceReference(TextBlock.ForegroundProperty, "Text.Tertiary");
            AddVisualChild(_text);
        }

        public void UpdateVisibility()
        {
            _text.Visibility = string.IsNullOrEmpty(_box.Text) ? Visibility.Visible : Visibility.Collapsed;
        }

        protected override int VisualChildrenCount => 1;

        protected override Visual GetVisualChild(int index) => _text;

        protected override Size MeasureOverride(Size constraint)
        {
            _text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return AdornedElement.RenderSize;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var inner = AdornedElement.RenderSize;
            var x = _box.Padding.Left + 2;
            var height = _text.DesiredSize.Height;
            var y = Math.Max(0, (inner.Height - height) / 2);
            _text.Arrange(new Rect(x, y, Math.Max(0, inner.Width - x - 6), height));
            return finalSize;
        }
    }
}
