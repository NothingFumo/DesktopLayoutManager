using DesktopLayoutManager.Core.Display;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.Core.Cli;

/// <summary>
///     命令行命令模式：<c>--capture &lt;json&gt;</c> 采集布局到文件、<c>--restore &lt;json&gt;</c> 按文件恢复、
///     <c>--clean-display-cache</c> 备份后清理显示缓存。
///     解析与执行在单实例检查之前完成（ADR-0002）：capture 只读、restore 只写位置、清理不改拓扑，与 GUI 并行安全。
/// </summary>
public static class CliRunner
{
    /// <summary>处理命令行命令；返回 true 表示已处理，调用方不应启动 GUI。</summary>
    /// <param name="cleanResult">
    ///     缓存清理结果回调：GUI 进程（WinExe）没有控制台，调用方可用它弹窗反馈；控制台场景传 null。
    /// </param>
    public static bool TryRun(string[] args, Action<string>? cleanResult = null)
    {
        if (Array.IndexOf(args, "--clean-display-cache") >= 0)
        {
            try
            {
                var cleaner = new DisplayCacheCleaner
                {
                    ActivePatterns = DisplayCacheCleaner.DetectActivePatterns().ToArray()
                };
                var preview = cleaner.DryRun();
                var backupDir = AppServices.Backup.CreateBackup();
                var deleted = cleaner.Clean();
                var message = $"已删除 {deleted.Count}/{preview.Count} 个缓存条目。备份目录：{backupDir}";
                Console.WriteLine(message);
                cleanResult?.Invoke(message);
            }
            catch (Exception ex)
            {
                var message = $"清理失败：{ex.Message}";
                Console.Error.WriteLine(message);
                cleanResult?.Invoke(message);
            }

            return true;
        }

        var i = Array.IndexOf(args, "--capture");
        if (i >= 0 && i + 1 < args.Length)
        {
            var snapshot = AppServices.Capture.Capture($"CLI {DateTime.Now:yyyy-MM-dd HH:mm}");
            SnapshotStore.SaveToFile(args[i + 1], snapshot);
            Console.WriteLine($"已采集 {snapshot.Layout.Icons.Count} 个图标 → {args[i + 1]}");
            return true;
        }

        i = Array.IndexOf(args, "--restore");
        if (i >= 0 && i + 1 < args.Length)
        {
            var snapshot = SnapshotStore.LoadFromFile(args[i + 1]);
            if (snapshot == null)
            {
                Console.Error.WriteLine($"布局文件无效：{args[i + 1]}");
                return true;
            }

            AppServices.Undo.Save(AppServices.Capture.Capture("撤销快照"));
            var result = AppServices.Restore.Restore(snapshot.Layout);
            var extra = result.RetriedCount > 0 ? $"（回读重试 {result.RetriedCount} 个）" : "";
            if (result.ClampedCount > 0) extra += $"（坐标钳制 {result.ClampedCount} 个）";
            Console.WriteLine($"已恢复 {result.RestoredCount}/{result.CurrentIconCount} 个图标{extra}");
            return true;
        }

        return false;
    }
}
