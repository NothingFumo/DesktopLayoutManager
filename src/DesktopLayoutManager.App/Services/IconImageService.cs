using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.App.Services;

/// <summary>
/// 图标图像服务：SHGetFileInfo/SHGetStockIconInfo 提取桌面图标 HICON，
/// 转换为 BitmapImage 并按名称缓存。特殊项（此电脑/回收站/控制面板）走 stock icon 映射。
/// HICON→PNG 在后台线程执行，BitmapImage.SetSource 必须回到 UI 线程。
/// </summary>
public sealed class IconImageService
{
    private const uint ShgfiIconExtraLarge = 0x000000102; // SHGFI_ICON | SHGFI_EXTRALARGEICON
    private const uint ShgfiSysIconIndex = 0x000004000;
    private const uint ShgsiSysIconIndex = 0x000004000;
    private const uint ShgsiLargeIcon = 0x000000000;
    private const uint IldTransparent = 0x00000001;
    private const int ShilLarge = 0;
    private const int ShilExtraLarge = 2;

    // SHSTOCKICONID
    private const uint SiconComputer = 0x0003;
    private const uint SiconRecycleBin = 0x0005;
    private const uint SiconControlPanel = 0x0008;

    private static readonly Dictionary<string, uint> StockIconIds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["::{20D04FE0-3AEA-1069-A2D8-08002B30309D}"] = SiconComputer, // 此电脑
        ["::{645FF040-5081-101B-9F08-00AA002F954E}"] = SiconRecycleBin, // 回收站
        ["::{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}"] = SiconControlPanel // 控制面板
    };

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

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref Shfileinfo psfi,
        uint cbFileInfo, uint uFlags);

    [DllImport("shell32.dll")]
    private static extern int SHGetStockIconInfo(uint siid, uint uFlags, ref ShstockiconInfo psii);

    [DllImport("shell32.dll")]
    private static extern int SHGetImageList(int iImageList, ref Guid riid, out IntPtr ppv);

    [DllImport("comctl32.dll")]
    private static extern IntPtr ImageList_GetIcon(IntPtr himl, int i, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static readonly Guid IidIImageList = new("46EB5926-582E-4017-9FDF-E8998DAA0950"); // 不再直接 ref

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShstockiconInfo
    {
        public uint cbSize;
        public IntPtr hIcon;
        public int iSysImageIndex;
        public int iIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szPath;
    }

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
                bmp.SetSource(stream); // 必须 UI 线程；图像持有流引用
                tcs.TrySetResult(bmp);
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

    /// <summary>提取图标并转 PNG 字节（后台线程安全）。</summary>
    private static byte[]? ExtractPng(string name)
    {
        try
        {
            var handle = ExtractIcon(name);
            if (handle == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                using var icon = System.Drawing.Icon.FromHandle(handle);
                using var bitmap = icon.ToBitmap();
                using var ms = new MemoryStream();
                bitmap.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                return ms.ToArray();
            }
            finally
            {
                DestroyIcon(handle);
            }
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 提取图标句柄（系统图像列表，与桌面 ListView 完全一致）：
    /// 文件/快捷方式走 SHGetFileInfo(SHGFI_SYSICONINDEX)，系统项走 SHGetStockIconInfo(SHGSI_SYSICONINDEX)，
    /// 索引统一映射到 SHIL_LARGE 系统图像列表取图标。
    /// </summary>
    private static IntPtr ExtractIcon(string name)
    {
        if (StockIconIds.TryGetValue(name, out uint stockId))
        {
            var info = new ShstockiconInfo
            {
                cbSize = (uint)Marshal.SizeOf<ShstockiconInfo>(),
                szPath = "" // 避免 null 字符串封送导致 E_INVALIDARG
            };
            if (SHGetStockIconInfo(stockId, ShgsiSysIconIndex | ShgsiLargeIcon, ref info) == 0)
            {
                // 桌面图标≈48px（IconSize 39 × 125%）：用 EXTRALARGE 系统列表与桌面一致
                return SystemImageListIcon(info.iSysImageIndex, ShilExtraLarge);
            }
        }

        // 名称 → 桌面完整路径（图标可能位于用户桌面或公共桌面；补 .lnk/.url 候选）
        // 48px 直取（EXTRALARGE）：.lnk 解析目标图标、.url 解析 IconFile 字段 → 与桌面一致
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
                return fi.hIcon;
            }
        }

        // 兜底：系统图像列表（按扩展名的通用图标）
        if (SHGetFileInfo(name, 0, ref fi, (uint)Marshal.SizeOf<Shfileinfo>(), ShgfiSysIconIndex) != IntPtr.Zero)
        {
            return SystemImageListIcon(fi.iIcon, ShilLarge);
        }

        return IntPtr.Zero;
    }

    /// <summary>系统图像列表取图标（SHIL_LARGE=32px / SHIL_EXTRALARGE=48px 桌面标准）。</summary>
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
