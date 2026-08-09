using System.Diagnostics;

namespace DesktopLayoutManager.Core.Services;

/// <summary>
/// Explorer 进程托管：停止（带重试）与启动。缓存重置流程的组件。
/// </summary>
public static class ExplorerService
{
    /// <summary>强制停止全部 Explorer 进程（带重试）。返回是否成功。</summary>
    public static bool Stop(int attempts = 5, TimeSpan? retryDelay = null)
    {
        retryDelay ??= TimeSpan.FromSeconds(1);
        for (int i = 0; i < attempts; i++)
        {
            var processes = Process.GetProcessesByName("explorer");
            if (processes.Length == 0)
            {
                return true;
            }

            foreach (var p in processes)
            {
                try
                {
                    p.Kill();
                    p.WaitForExit(3000);
                }
                catch
                {
                    // 继续重试
                }
                finally
                {
                    p.Dispose();
                }
            }

            Thread.Sleep(retryDelay.Value);
        }

        return Process.GetProcessesByName("explorer").Length == 0;
    }

    /// <summary>启动 Explorer（若未运行）。</summary>
    public static void Start()
    {
        if (Process.GetProcessesByName("explorer").Length > 0)
        {
            return;
        }

        var system32 = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(system32, "explorer.exe"),
            UseShellExecute = true
        });
    }
}
