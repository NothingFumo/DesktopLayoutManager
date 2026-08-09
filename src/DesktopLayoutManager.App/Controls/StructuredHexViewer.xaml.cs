using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.UI;

namespace DesktopLayoutManager.App.Controls;

/// <summary>字节区间分段（结构化着色用）。</summary>
public sealed record HexSegment(string Label, int Start, int Length, Color Color);

/// <summary>
/// 结构化十六进制查看器：按分段着色的字节视图（文件头/记录区/尾部/坐标表），
/// 点击行触发 ByteRangeClicked，可高亮指定字节区间（HighlightRange）并滚动定位。
/// </summary>
public sealed partial class StructuredHexViewer : UserControl
{
    private byte[] _bytes = [];
    private IReadOnlyList<HexSegment> _segments = [];
    private readonly List<LineModel> _lines = [];
    private (int Start, int Length)? _highlight;

    /// <summary>点击行：字节偏移 + 行长度。</summary>
    public event Action<int, int>? ByteRangeClicked;

    public StructuredHexViewer()
    {
        InitializeComponent();
    }

    private sealed record LineModel(
        string OffsetText, string HexText, string AsciiText,
        Color KindColor, Color BackgroundColor);

    /// <summary>设置字节与分段并渲染。</summary>
    public void SetBytes(byte[] bytes, IReadOnlyList<HexSegment> segments)
    {
        _bytes = bytes;
        _segments = segments;
        _highlight = null;
        BuildLines();
    }

    /// <summary>高亮指定字节区间并滚动到可见。</summary>
    public void HighlightRange(int start, int length)
    {
        _highlight = (start, Math.Max(length, 1));
        BuildLines();
        if (_lines.Count > 0)
        {
            int lineIndex = Math.Clamp(start / 16, 0, _lines.Count - 1);
            LineList.ScrollIntoView(_lines[lineIndex]);
        }
    }

    public void ClearHighlight() => HighlightRange(-1, 0);

    private void BuildLines()
    {
        _lines.Clear();
        Color defaultColor = Color.FromArgb(255, 128, 128, 128);
        for (int offset = 0; offset < _bytes.Length; offset += 16)
        {
            int count = Math.Min(16, _bytes.Length - offset);
            var lineBytes = _bytes.AsSpan(offset, count);
            var hex = new StringBuilder();
            var ascii = new StringBuilder();
            for (int i = 0; i < 16; i++)
            {
                if (i < count)
                {
                    hex.Append(lineBytes[i].ToString("X2")).Append(' ');
                    ascii.Append(lineBytes[i] is >= 32 and <= 126 ? (char)lineBytes[i] : '.');
                }
                else
                {
                    hex.Append("   ");
                    ascii.Append(' ');
                }
            }

            // 行主分段着色（取覆盖该行起点最长的分段）
            Color kindColor = defaultColor;
            foreach (var seg in _segments)
            {
                if (offset >= seg.Start && offset < seg.Start + seg.Length)
                {
                    kindColor = seg.Color;
                }
            }

            bool highlighted = _highlight is { } h && offset < h.Start + h.Length && offset + 16 > h.Start;
            var background = highlighted
                ? Color.FromArgb(70, 0, 120, 212)
                : Color.FromArgb(0, 0, 0, 0);
            _lines.Add(new LineModel(
                offset.ToString("X6"),
                hex.ToString().TrimEnd(),
                ascii.ToString(),
                kindColor,
                background));
        }

        LineList.ItemsSource = _lines;
    }

    private void LineList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is LineModel line)
        {
            ByteRangeClicked?.Invoke(Convert.ToInt32(line.OffsetText, 16), 16);
        }
    }
}
