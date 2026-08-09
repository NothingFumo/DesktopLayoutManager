using System.Diagnostics;
using System.Runtime.InteropServices;
using DesktopLayoutManager.Core.Model;

namespace DesktopLayoutManager.Core.Display;

/// <summary>
/// 通过 DisplaySwitch.exe 切换 Win+P 显示模式。
/// </summary>
public sealed class DisplaySwitcher
{
    private static readonly string DisplaySwitchPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "DisplaySwitch.exe");

    public bool IsAvailable => File.Exists(DisplaySwitchPath);

    /// <summary>切换显示模式并等待指定秒数（Explorer 重排图标需要时间）。</summary>
    public void Switch(DisplayMode mode, int delaySeconds = 8)
    {
        if (!IsAvailable)
        {
            throw new FileNotFoundException($"未找到 {DisplaySwitchPath}。");
        }

        string arg = mode switch
        {
            DisplayMode.Internal => "/internal",
            DisplayMode.Clone => "/clone",
            DisplayMode.Extend => "/extend",
            DisplayMode.External => "/external",
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };

        using var p = Process.Start(new ProcessStartInfo
        {
            FileName = DisplaySwitchPath,
            Arguments = arg,
            UseShellExecute = true
        });

        if (delaySeconds > 0)
        {
            Thread.Sleep(TimeSpan.FromSeconds(delaySeconds));
        }
    }
}

/// <summary>
/// 显示器缓存清理（脚本四）：删除 GraphicsDrivers 下不包含活动显示器标识的条目。
/// 需要管理员权限；删除前应 dry-run 预览清单。
/// </summary>
public sealed class DisplayCacheCleaner
{
    private static readonly string[] Roots =
    [
        @"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers\Configuration",
        @"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers\Connectivity",
        @"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers\ScaleFactors",
        @"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers\MonitorDataStore"
    ];

    /// <summary>活动显示器标识列表（如 LEN9053）；不在列表中的条目将被清理。</summary>
    public IReadOnlyList<string> ActivePatterns { get; init; } = [];

    /// <summary>返回将删除的条目清单（不执行删除）。</summary>
    public IReadOnlyList<CacheEntry> DryRun()
    {
        var result = new List<CacheEntry>();
        foreach (var root in Roots)
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                root.Replace(@"HKLM\", string.Empty));
            if (key == null)
            {
                continue;
            }

            foreach (var child in key.GetSubKeyNames())
            {
                if (!IsActive(child))
                {
                    result.Add(new CacheEntry(root, child));
                }
            }
        }

        return result;
    }

    /// <summary>执行清理（管理员权限）。返回实际删除的条目。</summary>
    public IReadOnlyList<CacheEntry> Clean()
    {
        var deleted = new List<CacheEntry>();
        foreach (var root in Roots)
        {
            var path = root.Replace(@"HKLM\", string.Empty);
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(path, writable: true);
            if (key == null)
            {
                continue;
            }

            foreach (var child in key.GetSubKeyNames())
            {
                if (!IsActive(child))
                {
                    key.DeleteSubKeyTree(child, throwOnMissingSubKey: false);
                    deleted.Add(new CacheEntry(root, child));
                }
            }
        }

        return deleted;
    }

    /// <summary>
    /// 自动检测活动显示器标识：取 Connectivity 中"裸条目"（单 ^ 分隔，即内屏单独连接）的前缀。
    /// 兜底 Enum\DISPLAY 子键。结果仅供参考，删除前必须预览。
    /// </summary>
    public static IReadOnlyList<string> DetectActivePatterns()
    {
        var result = new List<string>();
        using var conn = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
            @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers\Connectivity");
        if (conn != null)
        {
            // 裸条目：名称不含第二个 ^，如 LEN90530_2D_07E3_EB^5429CA...
            var bare = conn.GetSubKeyNames()
                .Where(n => n.Count(c => c == '^') == 1)
                .OrderBy(n => n.Length)
                .FirstOrDefault();
            if (bare != null)
            {
                var prefix = bare.Split('^')[0];
                if (prefix.Length > 0)
                {
                    result.Add(prefix);
                    // 去尾数字基标识（LEN90530 → LEN9053），覆盖两种命名
                    var trimmed = System.Text.RegularExpressions.Regex.Replace(prefix, @"\d+$", string.Empty);
                    if (trimmed.Length >= 4 && trimmed != prefix)
                    {
                        result.Add(trimmed);
                    }
                }
            }
        }

        using var enumKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
            @"SYSTEM\CurrentControlSet\Enum\DISPLAY");
        if (enumKey != null)
        {
            foreach (var name in enumKey.GetSubKeyNames())
            {
                if (!result.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    result.Add(name);
                }
            }
        }

        return result;
    }

    private bool IsActive(string name)
    {
        foreach (var pattern in ActivePatterns)
        {
            if (name.Contains(pattern, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>显示缓存条目（根键 + 子键名）。</summary>
public sealed record CacheEntry(string Root, string Name);
