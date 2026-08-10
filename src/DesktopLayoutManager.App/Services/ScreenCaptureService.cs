using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DesktopLayoutManager.App.Services;

/// <summary>
///     屏幕截图服务（Q2 的"截图对照"模式）：BitBlt 抓取主屏区域转 PNG。
///     注意：桌面常被窗口遮挡，截图不等于真实桌面，仅作布局对照。
/// </summary>
public static class ScreenCaptureService
{
    private const uint SrcCopy = 0x00CC0020;

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hDC, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int width, int height,
        IntPtr hdcSrc, int xSrc, int ySrc, uint rop);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hDC);

    /// <summary>抓取指定屏幕区域（虚拟屏幕坐标）为 BitmapImage；失败返回 null。</summary>
    public static BitmapImage? Capture(int x, int y, int width, int height)
    {
        var screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return null;

        var memDc = IntPtr.Zero;
        var bitmap = IntPtr.Zero;
        var oldBitmap = IntPtr.Zero;
        try
        {
            memDc = CreateCompatibleDC(screenDc);
            bitmap = CreateCompatibleBitmap(screenDc, width, height);
            if (memDc == IntPtr.Zero || bitmap == IntPtr.Zero) return null;

            oldBitmap = SelectObject(memDc, bitmap);
            if (!BitBlt(memDc, 0, 0, width, height, screenDc, x, y, SrcCopy)) return null;

            using var bmp = Image.FromHbitmap(bitmap);
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            ms.Position = 0;
            using var ras = ms.AsRandomAccessStream();
            var image = new BitmapImage();
            image.SetSource(ras);
            return image;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (oldBitmap != IntPtr.Zero) SelectObject(memDc, oldBitmap);

            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);

            if (memDc != IntPtr.Zero) DeleteDC(memDc);

            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }
}