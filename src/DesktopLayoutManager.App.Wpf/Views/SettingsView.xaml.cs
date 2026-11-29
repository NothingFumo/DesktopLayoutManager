using System.Windows;
using System.Windows.Controls;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.App.Wpf.Views;

/// <summary>设置页（WPF 版）。</summary>
public partial class SettingsView : UserControl
{
    /// <summary>初始化期间设置控件值会触发事件，避免把加载当成用户修改。</summary>
    private bool _initializing = true;

    public SettingsView()
    {
        InitializeComponent();
        var s = AppServices.Settings;
        GuardSwitch.IsChecked = s.GuardEnabled;
        AutoStartSwitch.IsChecked = AppServices.IsAutoStartEnabled;
        switch (s.Theme)
        {
            case "Light":
                ThemeLight.IsChecked = true;
                break;
            case "Dark":
                ThemeDark.IsChecked = true;
                break;
            default:
                ThemeDefault.IsChecked = true;
                break;
        }

        _initializing = false;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        RefreshBackupInfo();
    }

    private void RefreshBackupInfo()
    {
        (int count, long bytes) = AppServices.Maintenance.BackupStats();
        string path = AppServices.Maintenance.BackupRoot;
        BackupInfoText.Text = count == 0
            ? $"备份：暂无（首次写操作前会自动创建）\n{path}"
            : $"备份：{count} 份 · {bytes / 1024.0 / 1024.0:0.0} MB\n{path}";
    }

    private void OpenBackups_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            AppServices.Maintenance.OpenBackupFolder();
            MaintenanceStatusText.Text = $"已打开备份目录：{AppServices.Maintenance.BackupRoot}";
        }
        catch (Exception ex)
        {
            MaintenanceStatusText.Text = $"打开失败：{ex.Message}";
        }
    }

    private async void CacheReset_Click(object sender, RoutedEventArgs e)
    {
        var confirm = System.Windows.MessageBox.Show(
            System.Windows.Window.GetWindow(this),
            "将先备份注册表与 IconLayouts，然后停止 Explorer、删除桌面布局缓存并重启 Explorer（桌面会闪一下）。\n\n仅在布局反复错乱、恢复无效时使用。继续？",
            "显示缓存重置",
            System.Windows.MessageBoxButton.OKCancel,
            System.Windows.MessageBoxImage.Warning,
            System.Windows.MessageBoxResult.Cancel);
        if (confirm != System.Windows.MessageBoxResult.OK) return;

        MaintenanceStatusText.Text = "正在重置（Explorer 会短暂重启）…";
        var result = await Task.Run(() => AppServices.Maintenance.ResetCache());
        MaintenanceStatusText.Text = result.Message +
                                     (result.BackupDirectory is { } dir ? $"（备份：{dir}）" : "");
        AppServices.History.Append($"缓存重置：{result.Message}",
            result.Succeeded ? GuardEventLevel.Success : GuardEventLevel.Error);
        RefreshBackupInfo();
    }

    public static void ApplyTheme(string theme)
    {
        // ModernWpf 官方主题 API
        ModernWpf.ThemeManager.Current.ApplicationTheme = theme switch
        {
            "Light" => ModernWpf.ApplicationTheme.Light,
            "Dark" => ModernWpf.ApplicationTheme.Dark,
            _ => null // 跟随系统
        };
    }

    /// <summary>主题单选即时生效并持久化。</summary>
    private void Theme_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;

        string theme = ThemeDark.IsChecked == true ? "Dark" : ThemeLight.IsChecked == true ? "Light" : "Default";
        AppServices.Settings.Theme = theme;
        AppServices.Settings.Save();
        ApplyTheme(theme);
        AppServices.History.Append($"主题已切换：{theme}");
    }

    private void GuardEnabled_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;

        bool enabled = GuardSwitch.IsChecked == true;
        AppServices.Settings.GuardEnabled = enabled;
        AppServices.Settings.Save();

        var guard = AppServices.CreateGuardIfNeeded();
        if (enabled) guard.Start();
        else guard.Stop();

        AppServices.History.Append($"守护已{(enabled ? "启用" : "停用")}");
    }

    private void AutoStart_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;

        bool enabled = AutoStartSwitch.IsChecked == true;
        AppServices.IsAutoStartEnabled = enabled;
        AppServices.Settings.Save();
        AppServices.History.Append($"开机自启已{(enabled ? "启用" : "停用")}");
    }

    private void RerunWizard_Click(object sender, RoutedEventArgs e)
    {
        AppServices.Settings.FirstRunDone = false;
        AppServices.Settings.Save();
        AppServices.History.Append("已重置首启引导标记并重新打开引导");
        if (System.Windows.Application.Current is App app)
        {
            app.ShowFirstRunWizardPublic();
        }
    }
}
