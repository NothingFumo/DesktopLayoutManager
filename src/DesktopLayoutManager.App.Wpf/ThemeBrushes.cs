using System.Windows;
using System.Windows.Media;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.App.Wpf;

/// <summary>
///     主题感知的语义刷子：优先取当前主题字典（Themes/Fluent.*.xaml）里的刷子，
///     取不到时回退到固定色，保证控件在任何主题下都有可读对比度。
/// </summary>
internal static class ThemeBrushes
{
    public static Brush Primary => Get("Text.Primary", Color.FromRgb(0, 0, 0));
    public static Brush Secondary => Get("Text.Secondary", Color.FromRgb(138, 138, 138));
    public static Brush Tertiary => Get("Text.Tertiary", Color.FromRgb(114, 114, 114));
    public static Brush Accent => Get("Text.Accent", Color.FromRgb(0, 120, 212));
    public static Brush Success => Get("Text.Success", Color.FromRgb(16, 124, 16));
    public static Brush Caution => Get("Text.Caution", Color.FromRgb(157, 93, 0));
    public static Brush Error => Get("Text.Error", Color.FromRgb(196, 43, 28));

    /// <summary>守护事件级别 → 语义色（成功/警告/错误/信息）。</summary>
    public static Brush ForLevel(GuardEventLevel level) => level switch
    {
        GuardEventLevel.Success => Success,
        GuardEventLevel.Warning => Caution,
        GuardEventLevel.Error => Error,
        _ => Secondary
    };

    private static Brush Get(string key, Color fallback) =>
        Application.Current?.TryFindResource(key) as Brush ?? new SolidColorBrush(fallback);
}
