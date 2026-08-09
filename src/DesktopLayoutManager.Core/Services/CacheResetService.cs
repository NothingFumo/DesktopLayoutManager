using DesktopLayoutManager.Core.Registry;

namespace DesktopLayoutManager.Core.Services;

/// <summary>缓存重置结果。</summary>
public sealed record CacheResetResult(
    bool Succeeded,
    string Message,
    string? BackupDirectory,
    bool RestoredViewState);

/// <summary>
/// 缓存重置流程（文档 6.2 验证过的方案）：
/// 备份 → 停止 Explorer → 删除整个桌面 Bag 键（保留非布局视图值）→ 写回视图值 → 启动 Explorer。
/// 只删 IconLayouts 无效（Explorer 重启后旧多模式布局会重生），必须整键删除。
/// 失败时自动回滚已备份的注册表值。
/// </summary>
public sealed class CacheResetService
{
    private readonly ShellBagStore _shellBag;
    private readonly BackupService _backup;

    public CacheResetService(ShellBagStore shellBag, BackupService backup)
    {
        _shellBag = shellBag;
        _backup = backup;
    }

    /// <summary>执行完整重置流程。</summary>
    public CacheResetResult Reset()
    {
        string? backupDir = null;
        try
        {
            // 1. 备份（含 Shell Bag 注册表导出 + IconLayouts.bin）
            backupDir = _backup.CreateBackup();

            // 2. 停止 Explorer
            if (!ExplorerService.Stop())
            {
                return new CacheResetResult(false, "无法停止 Explorer，已中止。", backupDir, false);
            }

            try
            {
                // 3. 读取需要保留的视图值
                var viewState = _shellBag.ReadViewState();

                // 4. 删除整键
                _shellBag.DeleteDesktopBag();

                // 5. 重建并写回非布局视图值
                _shellBag.RestoreViewState(viewState);

                return new CacheResetResult(true, "缓存重置完成，正在启动 Explorer…", backupDir, true);
            }
            catch (Exception ex)
            {
                // 6. 失败回滚：从备份恢复
                Rollback(backupDir);
                return new CacheResetResult(false, $"重置失败并已回滚：{ex.Message}", backupDir, false);
            }
            finally
            {
                // 无论成功失败都恢复桌面
                ExplorerService.Start();
            }
        }
        catch (Exception ex)
        {
            ExplorerService.Start();
            return new CacheResetResult(false, $"重置异常：{ex.Message}", backupDir, false);
        }
    }

    private static void Rollback(string backupDir)
    {
        if (backupDir == null || !Directory.Exists(backupDir))
        {
            return;
        }

        var regFile = Path.Combine(backupDir, "01-HKCU-Shell-Bags-1-Desktop.reg");
        if (File.Exists(regFile))
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("reg.exe", $"import \"{regFile}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            })?.WaitForExit(10_000);
        }
    }
}
