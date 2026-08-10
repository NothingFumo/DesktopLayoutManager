using System.Drawing;
using System.Text;

namespace DesktopLayoutManager.Core.Model;

/// <summary>
///     规范化显示器拓扑标识：屏幕数 + 各屏逻辑边界 + 主屏索引 + DPI。
///     用于为不同显示器配置匹配各自布局。
/// </summary>
public sealed record TopologySignature
{
    public int ScreenCount { get; init; }

    /// <summary>按设备名排序的屏幕逻辑边界（左上角坐标 + 宽高）。</summary>
    public IReadOnlyList<ScreenBounds> Screens { get; init; } = [];

    public int PrimaryScreenIndex { get; init; }

    public int Dpi { get; init; }

    /// <summary>稳定哈希，用于布局文件的匹配键。</summary>
    public string Key
    {
        get
        {
            var sb = new StringBuilder();
            sb.Append(ScreenCount).Append(':').Append(PrimaryScreenIndex).Append(':').Append(Dpi).Append(':');
            foreach (var s in Screens)
                sb.Append(s.X).Append(',').Append(s.Y).Append('+').Append(s.Width).Append('x').Append(s.Height)
                    .Append(';');
            return sb.ToString();
        }
    }

    public override string ToString()
    {
        return Key;
    }
}

/// <summary>单屏逻辑边界。</summary>
public sealed record ScreenBounds(string DeviceName, int X, int Y, int Width, int Height)
{
    public static ScreenBounds From(Rect bounds, string deviceName)
    {
        return new ScreenBounds(deviceName, bounds.X, bounds.Y, bounds.Width, bounds.Height);
    }
}

/// <summary>简单矩形（与 System.Drawing 解耦，便于序列化）。</summary>
public readonly record struct Rect(int X, int Y, int Width, int Height)
{
    public static Rect From(Rectangle r)
    {
        return new Rect(r.X, r.Y, r.Width, r.Height);
    }
}