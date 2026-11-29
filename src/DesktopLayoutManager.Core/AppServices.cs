using DesktopLayoutManager.Core.Cli;
using DesktopLayoutManager.Core.Guard;
using DesktopLayoutManager.Core.Interop;
using DesktopLayoutManager.Core.Model;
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
        Settings = SettingsStore.Load();
        SnapshotRestore = new SnapshotRestoreService(Desktop, SnapshotStore, Restore,
            Settings.MinMatchRatio, Settings.MaxCountDeviation);
        Export = new ExportBundleService(ShellBag, Backup);
        CacheReset = new CacheResetService(ShellBag, Backup);
        Maintenance = new MaintenanceService(Backup, CacheReset);
        History = new GuardHistoryStore(AppData);
        Undo = new UndoSnapshotStore(SnapshotsDir);
        Visibility = new IconVisibilityService(ShellBag);
        Groups = new IconGroupStore(Path.Combine(AppData, "icon-groups.json"));
    }

    public static DesktopListView ListView { get; }

    /// <summary>桌面图标读写 seam（PIDL 优先，ListView 回退）。</summary>
    public static IDesktopIcons Desktop { get; }
    public static ShellBagStore ShellBag { get; }
    public static SnapshotStore SnapshotStore { get; }
    public static BackupService Backup { get; }
    public static LayoutCaptureService Capture { get; }
    public static LayoutRestoreService Restore { get; }

    /// <summary>统一恢复入口：选择 + 质量门 + 执行（守护与 UI 共用）。</summary>
    public static SnapshotRestoreService SnapshotRestore { get; }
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

    /// <summary>命令行执行所需服务（壳传给它，Core 的 CLI 不依赖静态定位器）。</summary>
    public static CliServices CliServices()
    {
        return new CliServices(SnapshotStore, Capture, Restore, Undo, Backup);
    }

    /// <summary>最近一次本应用发起的显示模式（无记录时为 null）。</summary>
    public static DisplayMode? LastKnownDisplayMode =>
        Enum.TryParse<DisplayMode>(Settings.LastDisplayMode, out var mode) ? mode : null;

    /// <summary>
    ///     切换显示模式后的恢复：记录模式 → 统一选择/质量门/执行。
    ///     模式记录供守护在拓扑变化时优先匹配「模式覆盖」快照，避免手动与自动选到不同快照。
    /// </summary>
    public static RestoreAttempt RestoreAfterSwitch(DisplayMode mode)
    {
        Settings.LastDisplayMode = mode.ToString();
        Settings.Save();
        return SnapshotRestore.RestoreBest(mode);
    }

    /// <summary>创建守护（参数取自设置）。</summary>
    public static LayoutGuard CreateGuard()
    {
        var guard = new LayoutGuard(Desktop, SnapshotRestore, new GuardOptions
        {
            StabilitySamples = Settings.StabilitySamples,
            StabilityTimeoutSeconds = Settings.StabilityTimeoutSeconds,
            MinMatchRatio = Settings.MinMatchRatio,
            MaxCountDeviation = Settings.MaxCountDeviation,
            DriftCheckEnabled = Settings.GuardDriftCheck,
            DriftCheckSeconds = Settings.GuardDriftSeconds,
            DriftThresholdRatio = Settings.GuardDriftRatio,
            DriftMinimumIcons = Settings.GuardDriftMinIcons
        }, () => LastKnownDisplayMode)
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