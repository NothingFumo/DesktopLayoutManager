using DesktopLayoutManager.Core.Guard;
using DesktopLayoutManager.Core.Interop;
using DesktopLayoutManager.Core.Registry;
using DesktopLayoutManager.Core.Services;
using Microsoft.Win32;

namespace DesktopLayoutManager.Core;

/// <summary>应用级共享服务与设置（单例）。</summary>
public static class AppServices
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "DesktopLayoutManager";

    public static readonly string AppData =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopLayoutManager");

    public static readonly string SnapshotsDir = Path.Combine(AppData, "snapshots");

    /// <summary>
    ///     备份目录放在应用数据目录，而不是桌面：
    ///     桌面上的备份文件夹本身会成为图标，污染布局快照与恢复（设计文档 §14.5 的既有教训）。
    /// </summary>
    public static readonly string BackupsDir = Path.Combine(AppData, "backups");

    static AppServices()
    {
        ListView = new DesktopListView();
        Desktop = DesktopIcons.CreateDefault();
        ShellBag = new ShellBagStore();
        SnapshotStore = new SnapshotStore(SnapshotsDir);
        Backup = new BackupService(BackupsDir);
        Capture = new LayoutCaptureService(Desktop, ShellBag);
        Restore = new LayoutRestoreService(Desktop);
        Export = new ExportBundleService(ShellBag, Backup);
        CacheReset = new CacheResetService(ShellBag, Backup);
        Maintenance = new MaintenanceService(Backup, CacheReset);
        History = new GuardHistoryStore(AppData);
        Undo = new UndoSnapshotStore(SnapshotsDir);
        Visibility = new IconVisibilityService(ShellBag);
        Groups = new IconGroupStore(Path.Combine(AppData, "icon-groups.json"));
        Settings = SettingsStore.Load();
    }

    public static DesktopListView ListView { get; }

    /// <summary>桌面图标读写 seam（PIDL 优先，ListView 回退）。</summary>
    public static IDesktopIcons Desktop { get; }
    public static ShellBagStore ShellBag { get; }
    public static SnapshotStore SnapshotStore { get; }
    public static BackupService Backup { get; }
    public static LayoutCaptureService Capture { get; }
    public static LayoutRestoreService Restore { get; }
    public static ExportBundleService Export { get; }
    public static CacheResetService CacheReset { get; }

    /// <summary>维护入口：备份统计/打开目录、缓存重置。</summary>
    public static MaintenanceService Maintenance { get; }
    public static GuardHistoryStore History { get; }
    public static UndoSnapshotStore Undo { get; }
    public static IconVisibilityService Visibility { get; }
    public static IconGroupStore Groups { get; }
    public static SettingsStore Settings { get; set; }

    public static LayoutGuard? Guard { get; private set; }

    public static bool IsAutoStartEnabled
    {
        get
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunValueName) is string value &&
                   value.Contains("--tray", StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey, true);
            if (value)
                key.SetValue(RunValueName, $"\"{CurrentProcessPath()}\" --tray");
            else
                key.DeleteValue(RunValueName, false);
        }
    }

    /// <summary>当前可执行文件路径（net48 无 Environment.ProcessPath）。</summary>
    private static string CurrentProcessPath()
    {
        return System.Diagnostics.Process.GetCurrentProcess().MainModule!.FileName;
    }

    /// <summary>创建守护（参数取自设置）。</summary>
    public static LayoutGuard CreateGuard()
    {
        var guard = new LayoutGuard(Desktop, SnapshotStore, Restore, new GuardOptions
        {
            StabilitySamples = Settings.StabilitySamples,
            StabilityTimeoutSeconds = Settings.StabilityTimeoutSeconds,
            MinMatchRatio = Settings.MinMatchRatio,
            MaxCountDeviation = Settings.MaxCountDeviation,
            DriftCheckEnabled = Settings.GuardDriftCheck
        })
        {
            PollInterval = TimeSpan.FromSeconds(Math.Max(2, Settings.GuardPollSeconds))
        };
        Guard = guard;
        return guard;
    }

    /// <summary>确保守护实例存在（App 启动时未创建的兜底）。</summary>
    public static LayoutGuard CreateGuardIfNeeded()
    {
        return Guard ?? CreateGuard();
    }
}