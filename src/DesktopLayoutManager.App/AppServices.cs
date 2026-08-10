using DesktopLayoutManager.Core.Display;
using DesktopLayoutManager.Core.Guard;
using DesktopLayoutManager.Core.Interop;
using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.Core.Registry;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.App;

/// <summary>应用级共享服务与设置（单例）。</summary>
public static class AppServices
{
    public static readonly string AppData =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopLayoutManager");

    public static readonly string SnapshotsDir = Path.Combine(AppData, "snapshots");
    public static readonly string BackupsDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "desktop-layout-backups");

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "DesktopLayoutManager";

    static AppServices()
    {
        ListView = new DesktopListView();
        ShellBag = new ShellBagStore();
        SnapshotStore = new SnapshotStore(SnapshotsDir);
        Backup = new BackupService(BackupsDir);
        Capture = new LayoutCaptureService(ListView, ShellBag);
        Restore = new LayoutRestoreService(ListView);
        Export = new ExportBundleService(ShellBag, Backup);
        CacheReset = new CacheResetService(ShellBag, Backup);
        History = new GuardHistoryStore(AppData);
        Undo = new UndoSnapshotStore(SnapshotsDir);
        Visibility = new IconVisibilityService(ShellBag);
        Groups = new IconGroupStore(Path.Combine(AppData, "icon-groups.json"));
        Settings = SettingsStore.Load();
    }

    public static DesktopListView ListView { get; }
    public static ShellBagStore ShellBag { get; }
    public static SnapshotStore SnapshotStore { get; }
    public static BackupService Backup { get; }
    public static LayoutCaptureService Capture { get; }
    public static LayoutRestoreService Restore { get; }
    public static ExportBundleService Export { get; }
    public static CacheResetService CacheReset { get; }
    public static GuardHistoryStore History { get; }
    public static UndoSnapshotStore Undo { get; }
    public static IconVisibilityService Visibility { get; }
    public static IconGroupStore Groups { get; }
    public static SettingsStore Settings { get; set; }

    public static LayoutGuard? Guard { get; private set; }

    /// <summary>创建守护（参数取自设置）。</summary>
    public static LayoutGuard CreateGuard()
    {
        var guard = new LayoutGuard(ListView, SnapshotStore, Restore, new GuardOptions
        {
            StabilitySamples = Settings.StabilitySamples,
            StabilityTimeoutSeconds = Settings.StabilityTimeoutSeconds,
            MinMatchRatio = Settings.MinMatchRatio,
            MaxCountDeviation = Settings.MaxCountDeviation
        });
        Guard = guard;
        return guard;
    }

    /// <summary>确保守护实例存在（App 启动时未创建的兜底）。</summary>
    public static LayoutGuard CreateGuardIfNeeded() => Guard ?? CreateGuard();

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
            {
                key.SetValue(RunValueName, $"\"{Environment.ProcessPath}\" --tray");
            }
            else
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
        }
    }
}
