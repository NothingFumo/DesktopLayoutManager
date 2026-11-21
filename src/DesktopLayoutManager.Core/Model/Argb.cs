namespace DesktopLayoutManager.Core.Model;

/// <summary>框架无关的 32 位 ARGB 颜色（WinUI/WPF 各自转成自己的 Color 类型）。</summary>
public readonly record struct Argb(byte A, byte R, byte G, byte B);
