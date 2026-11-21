using System.Diagnostics;

namespace DesktopLayoutManager.Core.Services;

/// <summary>
///     维护入口：备份统计/打开备份目录、显示缓存重置。
///     UI 只负责展示数字与确认，具体动作（含 Explorer 停止/重启）都在 Core。
/// </summary>
public sealed class MaintenanceService
{
    private readonly BackupService _backup;
    private readonly CacheResetService _cacheReset;

    public MaintenanceService(BackupService backup, CacheResetService cacheReset)
    {
        _backup = backup;
        _cacheReset = cacheReset;
    }

    public string BackupRoot => _backup.BackupRoot;

    /// <summary>备份份数与总占用（目录不存在时返回 0,0）。</summary>
    public (int Count, long TotalBytes) BackupStats()
    {
        try
        {
            if (!Directory.Exists(_backup.BackupRoot)) return (0, 0);

            var dirs = Directory.GetDirectories(_backup.BackupRoot);
            long total = 0;
            foreach (var dir in dirs)
                try
                {
                    total += Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                        .Sum(f => new FileInfo(f).Length);
                }
                catch
                {
                    // 单份备份不可读不影响整体统计
                }

            return (dirs.Length, total);
        }
        catch
        {
            return (0, 0);
        }
    }

    /// <summary>在资源管理器中打开备份目录（不存在则先创建）。</summary>
    public void OpenBackupFolder()
    {
        Directory.CreateDirectory(_backup.BackupRoot);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_backup.BackupRoot}\"")
        {
            UseShellExecute = true
        });
    }

    /// <summary>执行显示缓存重置（备份 → 停止 Explorer → 删除桌面 Bag → 重启 Explorer）。</summary>
    public CacheResetResult ResetCache()
    {
        return _cacheReset.Reset();
    }
}
