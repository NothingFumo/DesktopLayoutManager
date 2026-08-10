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

    /// <summary>显示名（ListView/快照）→ CLSID 路径：快照存的是桌面显示名（"此电脑"），
    /// 而图标提取需要 CLSID 路径（"::{20D04FE0-…}"）。</summary>
    private static readonly Dictionary<string, string> DisplayNameToClsid = new(StringComparer.OrdinalIgnoreCase)
    {
        ["此电脑"] = "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}",
        ["回收站"] = "::{645FF040-5081-101B-9F08-00AA002F954E}",
        ["控制面板"] = "::{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}"
    };

    /// <summary>提取图标并转 PNG 字节（后台线程安全；像素级保留 32bpp alpha）。</summary>
    private static byte[]? ExtractPng(string name)
    {
        try
        {
            // 显示名 → CLSID（快照页/图标管理页传显示名；布局编辑页传二进制 CLSID 名）
            if (DisplayNameToClsid.TryGetValue(name, out var clsidPath))
            {
                return SystemItemPng(clsidPath);
            }

            // 统一走 IShellItemImageFactory（对 CLSID/.lnk/.url/文件全类型可靠，
            // 正确处理 32bpp alpha 与 256px PNG 压缩帧）：
            if (name.StartsWith("::{", StringComparison.Ordinal))
            {
                return SystemItemPng(name);
            }

            string[] candidates = CandidatePaths(name);
            foreach (var candidate in candidates)
            {
                if (!System.IO.File.Exists(candidate))
                {
                    continue;
                }

                // .url：帧解析优先——IShellItemImageFactory 在 MTA 线程对 .url 返回白色图标
                // （.lnk/普通文件在 MTA 正常，见探针 STA/MTA 对照）
                if (candidate.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
                {
                    byte[]? urlPng = UrlIconPng(candidate);
                    if (urlPng != null)
                    {
                        return urlPng;
                    }
                }

                byte[]? png = SystemItemPng(candidate);
                if (png != null)
                {
                    return png;
                }
            }

            // 回退 1：SHGetFileInfo(EXTRALARGE) HICON → DrawIconEx
            var fi = new Shfileinfo();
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

    private static string[] CandidatePaths(string name)
    {
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        return
        [
            Path.Combine(desktop, name), Path.Combine(desktop, name + ".lnk"), Path.Combine(desktop, name + ".url"),
            Path.Combine(common, name), Path.Combine(common, name + ".lnk"), Path.Combine(common, name + ".url")
        ];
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

    /// <summary>.url 快捷方式：解析 IconFile 字段 → 直接读 .ico 帧 → PNG。
    /// 绕开 SHGetFileInfo HICON 链路：Steam 等图标的 256px PNG 压缩帧在 MTA 线程
    /// 经 DrawIconEx 绘制会得到白色图标；.ico 帧解析（32bpp 优先 + 8bpp 索引 + AND 掩码）稳定。</summary>
    private static byte[]? UrlIconPng(string urlPath)
    {
        string? iconFile = null;
        foreach (var line in System.IO.File.ReadAllLines(urlPath))
        {
            if (line.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase))
            {
                iconFile = line["IconFile=".Length..].Trim();
                break;
            }
        }

        if (string.IsNullOrEmpty(iconFile) || !System.IO.File.Exists(iconFile))
        {
            return null;
        }

        try
        {
            return IcoFramePng(System.IO.File.ReadAllBytes(iconFile));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>.ico 文件帧解析：选 32bpp 优先、其次 8bpp 的最接近 48px 的 BMP 帧，提取像素 → PNG。
    /// 跳过 256px PNG 压缩帧（w=0/h=0）。</summary>
    private static byte[]? IcoFramePng(byte[] bytes)
    {
        if (bytes.Length < 6)
        {
            return null;
        }

        int count = BitConverter.ToUInt16(bytes, 4);
        var candidates = new List<(int Score, int Bpp, int Index)>();
        for (int i = 0; i < count; i++)
        {
            int off = 6 + i * 16;
            int w = bytes[off], h = bytes[off + 1];
            if (w == 0 || h == 0)
            {
                continue; // 256px PNG 压缩帧
            }

            int dataOff = BitConverter.ToInt32(bytes, off + 12);
            if (dataOff + 4 > bytes.Length || bytes[dataOff] != 0x28)
            {
                continue; // 非 BITMAPINFOHEADER 帧
            }

            int frameBpp = BitConverter.ToUInt16(bytes, dataOff + 14);
            candidates.Add((Math.Abs(w - IconSize), frameBpp, i));
        }

        var best = candidates
            .OrderBy(c => c.Bpp == 32 ? 0 : c.Bpp == 8 ? 1 : 2)
            .ThenBy(c => c.Score)
            .FirstOrDefault();
        if (best.Index == 0 && candidates.Count == 0)
        {
            return null;
        }

        int boff = 6 + best.Index * 16;
        int dataOffset = BitConverter.ToInt32(bytes, boff + 12);
        int headerSize = BitConverter.ToInt32(bytes, dataOffset);
        if (headerSize < 40)
        {
            return null;
        }

        int width = BitConverter.ToInt32(bytes, dataOffset + 4);
        int height = BitConverter.ToInt32(bytes, dataOffset + 8) / 2; // 图标位图高度含 AND 掩码
        int bpp = BitConverter.ToUInt16(bytes, dataOffset + 14);
        int pixelStart = dataOffset + headerSize;
        int stride = ((width * bpp + 31) / 32) * 4;

        using var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var rect = new Rectangle(0, 0, width, height);
        var data = bmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        if (bpp == 32)
        {
            for (int y = 0; y < height; y++)
            {
                int srcRow = pixelStart + (height - 1 - y) * stride; // bottom-up
                Marshal.Copy(bytes, srcRow, data.Scan0 + y * data.Stride, Math.Min(stride, data.Stride));
            }
        }
        else if (bpp == 8)
        {
            int paletteStart = pixelStart;
            int pixelStart8 = paletteStart + 256 * 4;
            int maskStride = ((width + 31) / 32) * 4;
            int maskStart = pixelStart8 + stride * height;
            for (int y = 0; y < height; y++)
            {
                int row = height - 1 - y;
                for (int x = 0; x < width; x++)
                {
                    byte idx = bytes[pixelStart8 + row * stride + x];
                    int pal = paletteStart + idx * 4;
                    byte bb = bytes[pal], gg = bytes[pal + 1], rr = bytes[pal + 2];
                    int maskByte = maskStart + y * maskStride + x / 8;
                    bool transparent = (bytes[maskByte] & (0x80 >> (x % 8))) != 0;
                    int argb = (transparent ? 0 : 255) << 24 | rr << 16 | gg << 8 | bb;
                    Marshal.WriteInt32(data.Scan0 + y * data.Stride + x * 4, argb);
                }
            }
        }
        else
        {
            bmp.UnlockBits(data);
            return null;
        }

        bmp.UnlockBits(data);
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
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
