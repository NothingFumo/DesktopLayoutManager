namespace DesktopLayoutManager.Core.Model;

/// <summary>框架无关的 32 位 ARGB 颜色（UI 侧转成自己的 Color 类型）。</summary>
public readonly record struct Argb(byte A, byte R, byte G, byte B);
