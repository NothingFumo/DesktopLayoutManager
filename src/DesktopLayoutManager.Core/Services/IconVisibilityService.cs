using System.Runtime.InteropServices;
using DesktopLayoutManager.Core.Registry;

namespace DesktopLayoutManager.Core.Services;

/// <summary>
/// 图标显隐服务：<c>attrib +h/-h</c>（SetFileAttributes）批量隐藏/显示桌面图标，
/// ItemPos 位置保护（隐藏前快照 → 显示后写回原位置）、桌面刷新（Progman WM_COMMAND 0x7103）。
/// 文件属性是显隐的唯一事实源；快照、守护、布局恢复均不记录隐藏状态
/// （隐藏图标不在桌面 ListView / IFolderView 中，天然退出布局管理）。
/// </summary>
public sealed class IconVisibilityService
{
    public const uint WmCommand = 0x0111;
    public const uint RefreshCommand = 0x7103;

    private readonly ShellBagStore _shellBag;
    private Dictionary<string, byte[]> _positionsSnapshot = [];

    public IconVisibilityService(ShellBagStore? shellBag = null)
    {
        _shellBag = shellBag ?? new ShellBagStore();
    }

    /// <summary>桌面图标条目（文件全名，含扩展名）。</summary>
    public sealed record DesktopItemInfo(string Name, string FullPath, bool IsHidden, bool IsPublic);

    /// <summary>批量操作结果。</summary>
    public sealed record VisibilityResult(int Success, IReadOnlyList<string> Failed);

    /// <summary>扫描用户 + 公共桌面（含隐藏属性）。</summary>
    public IReadOnlyList<DesktopItemInfo> Scan()
    {
        var result = new List<DesktopItemInfo>();
        string user = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        ScanInto(result, user, isPublic: false);
        if (!string.Equals(user, common, StringComparison.OrdinalIgnoreCase))
        {
            ScanInto(result, common, isPublic: true);
        }

        return result;
    }

    private static void ScanInto(List<DesktopItemInfo> result, string directory, bool isPublic)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (var path in Directory.EnumerateFiles(directory))
        {
            string name = Path.GetFileName(path);
            if (string.Equals(name, "desktop.ini", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            bool hidden = false;
            try
            {
                hidden = (File.GetAttributes(path) & FileAttributes.Hidden) != 0;
            }
            catch
            {
                // 权限/竞态：按可见处理
            }

            result.Add(new DesktopItemInfo(name, path, hidden, isPublic));
        }
    }

    /// <summary>批量隐藏：ItemPos 快照 → +h → 刷新桌面。</summary>
    public VisibilityResult Hide(IReadOnlyList<string> paths) => Apply(paths, hide: true);

    /// <summary>批量显示：-h → ItemPos 写回原位置 → 刷新桌面。</summary>
    public VisibilityResult Show(IReadOnlyList<string> paths) => Apply(paths, hide: false);

    private VisibilityResult Apply(IReadOnlyList<string> paths, bool hide)
    {
        int success = 0;
        var failed = new List<string>();
        var existing = paths.Where(File.Exists).ToList();
        if (hide)
        {
            // 隐藏前累积快照：多次隐藏合并，全部显示时一次写回
            foreach (var kv in _shellBag.ReadItemPositions())
            {
                _positionsSnapshot.TryAdd(kv.Key, kv.Value);
            }
        }

        foreach (var path in existing)
        {
            try
            {
                var attrs = File.GetAttributes(path);
                bool isHidden = (attrs & FileAttributes.Hidden) != 0;
                if (isHidden != hide)
                {
                    File.SetAttributes(path, hide ? attrs | FileAttributes.Hidden : attrs & ~FileAttributes.Hidden);
                }

                success++;
            }
            catch (Exception ex)
            {
                failed.Add($"{Path.GetFileName(path)}: {ex.Message}");
            }
        }

        if (!hide && _positionsSnapshot.Count > 0)
        {
            try
            {
                _shellBag.WriteItemPositions(_positionsSnapshot);
            }
            catch
            {
                // 注册表写失败不阻塞显隐操作本身
            }
        }

        RefreshDesktop();
        return new VisibilityResult(success, failed);
    }

    /// <summary>刷新桌面（Progman WM_COMMAND 0x7103，DesktopIcon 同款）。</summary>
    public static void RefreshDesktop()
    {
        IntPtr progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero)
        {
            SendMessage(progman, WmCommand, new IntPtr(RefreshCommand), IntPtr.Zero);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
