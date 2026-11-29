using System.Diagnostics;
using DesktopLayoutManager.Core.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace DesktopLayoutManager.App.Services;

/// <summary>
///     WinUI 侧图标图像 adapter：提取链在 <see cref="IconPngProvider" />（Core），
///     这里只做 PNG → BitmapImage 封送与按名称缓存。
/// </summary>
public sealed class IconImageService
{
    private readonly Dictionary<string, BitmapImage> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherQueue _dispatcher;

    public IconImageService(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
    }

    /// <summary>按名称取图标图像（缓存；取不到时返回 null）。</summary>
    public async Task<BitmapImage?> GetIconAsync(string name)
    {
        if (_cache.TryGetValue(name, out var cached)) return cached;

        var png = await Task.Run(() => IconPngProvider.GetPng(name));
        if (png == null)
        {
            Debug.WriteLine($"[IconImageService] 提取失败: {name}");
            return null;
        }

        var tcs = new TaskCompletionSource<BitmapImage?>();
        var enqueued = _dispatcher.TryEnqueue(() =>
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
                // 解码异步：等 ImageOpened/ImageFailed 确认结果，失败时返回 null（画布不显示空图）
                bmp.ImageOpened += (_, _) => tcs.TrySetResult(bmp);
                bmp.ImageFailed += (_, e) =>
                {
                    Debug.WriteLine($"[IconImageService] 解码失败: {name}: {e.ErrorMessage}");
                    tcs.TrySetResult(null);
                };
                bmp.SetSource(stream); // 必须 UI 线程；图像持有流引用
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[IconImageService] SetSource 失败: {name}: {ex.Message}");
                tcs.TrySetResult(null);
            }
        });

        if (!enqueued) return null;

        var image = await tcs.Task;
        if (image != null) _cache[name] = image;

        return image;
    }

    public void Clear()
    {
        _cache.Clear();
    }
}
