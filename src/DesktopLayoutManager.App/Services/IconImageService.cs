using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.App.Services;

/// <summary>
/// 图标图像服务：提取桌面图标并转 PNG → BitmapImage（按名称缓存）。
/// 提取路径（与桌面显示同源）：
/// - 系统项（CLSID 路径）：IShellItemImageFactory.GetImage（官方图标接口，正确处理 32bpp alpha）
/// - 文件/快捷方式：SHGetFileInfo(SHGFI_ICON|EXTRALARGEICON) 取 HICON → DrawIconEx 画到 DIB section
/// 像素统一走 GetDIBits/内存位（GDI+ Icon.ToBitmap 不保留 32bpp alpha，导致图标变黑/失色，已弃用）。
/// HICON→PNG 在后台线程执行，BitmapImage.SetSource 必须回到 UI 线程。
/// </summary>
public sealed class IconImageService
{
    private const uint ShgfiIconExtraLarge = 0x000000102; // SHGFI_ICON | SHGFI_EXTRALARGEICON
    private const uint ShgfiSysIconIndex = 0x000004000;
    private const uint IldTransparent = 0x00000001;
    private const int ShilLarge = 0;
    private const int IconSize = 48; // 桌面图标≈48px（IconSize 39 × 125%）
    private const uint SIIGBF_ICONONLY = 0x4;
    private const uint SIIGBF_BIGGERSIZEOK = 0x1;
    private const uint DiNormal = 0x3;

    private readonly DispatcherQueue _dispatcher;
    private readonly Dictionary<string, BitmapImage> _cache = new(StringComparer.OrdinalIgnoreCase);

    public IconImageService(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Shfileinfo
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Size
    {
        public int cx;
        public int cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader bmiHeader;
        public uint bmiColors;
    }

    [ComImport]
    [Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(Size size, uint flags, out IntPtr phbm);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref Shfileinfo psfi,
        uint cbFileInfo, uint uFlags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, ref Guid riid,
        out IntPtr ppv);

    [DllImport("shell32.dll")]
    private static extern int SHGetImageList(int iImageList, ref Guid riid, out IntPtr ppv);

    [DllImport("comctl32.dll")]
    private static extern IntPtr ImageList_GetIcon(IntPtr himl, int i, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern bool DrawIconEx(IntPtr hdc, int x, int y, IntPtr hIcon, int cx, int cy,
        uint istepIfAniCur, IntPtr hbrFlickerFreeDraw, uint diFlags);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BitmapInfo pbmi, uint usage,
        out IntPtr ppvBits, IntPtr hSection, uint offset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);

    [DllImport("gdi32.dll")]
    private static extern IntPtr GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint cLines, IntPtr lpvBits,
        ref BitmapInfo lpbmi, uint usage);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr h);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr h);

    private static readonly Guid IidIShellItemImageFactory = new("BCC18B79-BA16-442F-80C4-8A59C30C463B");
    private static readonly Guid IidIImageList = new("46EB5926-582E-4017-9FDF-E8998DAA0950");

    /// <summary>按名称取图标图像（缓存；取不到时返回 null）。</summary>
    public async Task<BitmapImage?> GetIconAsync(string name)
    {
        if (_cache.TryGetValue(name, out var cached))
        {
            return cached;
        }

        var png = await Task.Run(() => ExtractPng(name));
        if (png == null)
        {
            System.Diagnostics.Debug.WriteLine($"[IconImageService] 提取失败: {name}");
            return null;
        }

        var tcs = new TaskCompletionSource<BitmapImage?>();
        bool enqueued = _dispatcher.TryEnqueue(() =>
        {
            try
            {
                var stream = new InMemoryRandomAccessStream();
                using (var writer = new DataWriter(stream))
                {
                    writer.WriteBytes(png);
                    writer.StoreAsync().AsTask().Wait();
                    writer.DetachStream();
                }

                stream.Seek(0);
                var bmp = new BitmapImage();
                // 解码异步：等 ImageOpened/ImageFailed 确认结果，失败时返回 null（画布不再显示空图）
                bmp.ImageOpened += (_, _) => tcs.TrySetResult(bmp);
                bmp.ImageFailed += (_, e) =>
                {
                    System.Diagnostics.Debug.WriteLine($"[IconImageService] 解码失败: {name}: {e.ErrorMessage}");
                    tcs.TrySetResult(null);
                };
                bmp.SetSource(stream); // 必须 UI 线程；图像持有流引用
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[IconImageService] SetSource 失败: {name}: {ex.Message}");
                tcs.TrySetResult(null);
            }
        });

        if (!enqueued)
        {
            return null;
        }

        var image = await tcs.Task;
        if (image != null)
        {
            _cache[name] = image;
        }

        return image;
    }

    /// <summary>提取图标并转 PNG 字节（后台线程安全；像素级保留 32bpp alpha）。</summary>
    private static byte[]? ExtractPng(string name)
    {
        try
        {
            // 系统项（CLSID 路径）：IShellItemImageFactory 官方接口，与桌面同源
            if (name.StartsWith("::{", StringComparison.Ordinal))
            {
                return SystemItemPng(name);
            }

            // 文件/快捷方式：48px 直取（EXTRALARGE），.lnk 解析目标图标、.url 解析 IconFile
            var fi = new Shfileinfo();
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
            string[] candidates =
            [
                Path.Combine(desktop, name), Path.Combine(desktop, name + ".lnk"), Path.Combine(desktop, name + ".url"),
                Path.Combine(common, name), Path.Combine(common, name + ".lnk"), Path.Combine(common, name + ".url")
            ];
            foreach (var candidate in candidates)
            {
                if (SHGetFileInfo(candidate, 0, ref fi, (uint)Marshal.SizeOf<Shfileinfo>(), ShgfiIconExtraLarge) != IntPtr.Zero
                    && fi.hIcon != IntPtr.Zero)
                {
                    try
                    {
                        return HiconToPng(fi.hIcon);
                    }
                    finally
                    {
                        DestroyIcon(fi.hIcon);
                    }
                }
            }

            // 兜底：系统图像列表（按扩展名的通用图标）
            if (SHGetFileInfo(name, 0, ref fi, (uint)Marshal.SizeOf<Shfileinfo>(), ShgfiSysIconIndex) != IntPtr.Zero)
            {
                IntPtr handle = SystemImageListIcon(fi.iIcon, ShilLarge);
                if (handle != IntPtr.Zero)
                {
                    try
                    {
                        return HiconToPng(handle);
                    }
                    finally
                    {
                        DestroyIcon(handle);
                    }
                }
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>系统项（CLSID）：IShellItemImageFactory.GetImage → HBITMAP → GetDIBits 像素 → PNG。</summary>
    private static byte[]? SystemItemPng(string clsidPath)
    {
        Guid iid = IidIShellItemImageFactory;
        if (SHCreateItemFromParsingName(clsidPath, IntPtr.Zero, ref iid, out IntPtr factory) != 0
            || factory == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var getImage = (IShellItemImageFactory)Marshal.GetObjectForIUnknown(factory);
            var size = new Size { cx = IconSize, cy = IconSize };
            if (getImage.GetImage(size, SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK, out IntPtr hbm) != 0
                || hbm == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                return HbitmapToPng(hbm);
            }
            finally
            {
                DeleteObject(hbm);
            }
        }
        finally
        {
            Marshal.Release(factory);
        }
    }

    /// <summary>HICON → DrawIconEx 画到 32bpp DIB section → PNG（alpha 正确）。</summary>
    private static byte[]? HiconToPng(IntPtr hIcon)
    {
        IntPtr dc = CreateCompatibleDC(IntPtr.Zero);
        if (dc == IntPtr.Zero)
        {
            return null;
        }

        var bi = NewBitmapInfo(IconSize);
        IntPtr dib = CreateDIBSection(dc, ref bi, 0, out IntPtr bits, IntPtr.Zero, 0);
        if (dib == IntPtr.Zero || bits == IntPtr.Zero)
        {
            DeleteDC(dc);
            return null;
        }

        IntPtr old = SelectObject(dc, dib);
        DrawIconEx(dc, 0, 0, hIcon, IconSize, IconSize, 0, IntPtr.Zero, DiNormal);
        SelectObject(dc, old);
        byte[]? png = PixelsToPng(bits);
        DeleteObject(dib);
        DeleteDC(dc);
        return png;
    }

    /// <summary>HBITMAP → GetDIBits 读 32bpp 像素（premultiplied ARGB）→ PNG。</summary>
    private static byte[]? HbitmapToPng(IntPtr hbm)
    {
        IntPtr dc = CreateCompatibleDC(IntPtr.Zero);
        if (dc == IntPtr.Zero)
        {
            return null;
        }

        var bi = NewBitmapInfo(IconSize);
        IntPtr buf = Marshal.AllocHGlobal(IconSize * IconSize * 4);
        try
        {
            if (GetDIBits(dc, hbm, 0, IconSize, buf, ref bi, 0) == IntPtr.Zero)
            {
                return null;
            }

            return PixelsToPng(buf);
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
            DeleteDC(dc);
        }
    }

    private static BitmapInfo NewBitmapInfo(int size) => new()
    {
        bmiHeader = new BitmapInfoHeader
        {
            biSize = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
            biWidth = size,
            biHeight = -size, // top-down
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0
        }
    };

    /// <summary>premultiplied BGRA 像素 → PNG 字节（Format32bppPArgb 直包，GDI+ 编码时转 straight alpha）。</summary>
    private static byte[]? PixelsToPng(IntPtr bits)
    {
        using var bitmap = new Bitmap(IconSize, IconSize, IconSize * 4, PixelFormat.Format32bppPArgb, bits);
        using var ms = new MemoryStream();
        bitmap.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    /// <summary>系统图像列表取图标句柄。</summary>
    private static IntPtr SystemImageListIcon(int index, int listType)
    {
        Guid iid = IidIImageList;
        if (SHGetImageList(listType, ref iid, out IntPtr list) != 0 || list == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        return ImageList_GetIcon(list, index, IldTransparent);
    }

    public void Clear() => _cache.Clear();
}
