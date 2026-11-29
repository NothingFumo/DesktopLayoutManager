using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.App.Wpf.Services;

/// <summary>
///     WPF 侧图标图像 adapter：提取链在 <see cref="IconPngProvider" />（Core），
///     这里只做 PNG → BitmapImage 封送（OnLoad 同步解码）与按名称缓存。
/// </summary>
public sealed class IconImageService
{
    private readonly Dispatcher _dispatcher;
    private readonly Dictionary<string, BitmapImage> _cache = new(StringComparer.OrdinalIgnoreCase);

    public IconImageService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public async Task<BitmapImage?> GetIconAsync(string name)
    {
        if (_cache.TryGetValue(name, out var cached))
        {
            return cached;
        }

        var png = await Task.Run(() => IconPngProvider.GetPng(name));
        if (png == null)
        {
            return null;
        }

        var tcs = new TaskCompletionSource<BitmapImage?>();
        _dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.StreamSource = new MemoryStream(png);
                bmp.CacheOption = BitmapCacheOption.OnLoad; // 同步解码（流可立即释放）
                bmp.EndInit();
                bmp.Freeze(); // 跨线程安全
                tcs.TrySetResult(bmp);
            }
            catch
            {
                tcs.TrySetResult(null);
            }
        }));

        var image = await tcs.Task;
        if (image != null)
        {
            _cache[name] = image;
        }

        return image;
    }

    public void Clear() => _cache.Clear();
}
