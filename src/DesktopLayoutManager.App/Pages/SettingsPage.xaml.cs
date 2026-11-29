using DesktopLayoutManager.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DesktopLayoutManager.App.Pages;

public sealed partial class SettingsPage : Page
{
    /// <summary>初始化期间设置控件值会触发事件，避免把加载当成用户修改。</summary>
    private bool _initializing = true;

    public SettingsPage()
    {
        InitializeComponent();
        var s = AppServices.Settings;
        GuardSwitch.IsOn = s.GuardEnabled;
        AutoStartSwitch.IsOn = AppServices.IsAutoStartEnabled;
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
        var (count, bytes) = AppServices.Maintenance.BackupStats();
        var path = AppServices.Maintenance.BackupRoot;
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
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "显示缓存重置",
            Content = "将先备份注册表与 IconLayouts，然后停止 Explorer、删除桌面布局缓存并重启 Explorer（桌面会闪一下）。\n\n仅在布局反复错乱、恢复无效时使用。继续？",
            PrimaryButtonText = "重置",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        MaintenanceStatusText.Text = "正在重置（Explorer 会短暂重启）…";
        var result = await Task.Run(() => AppServices.Maintenance.ResetCache());
        MaintenanceStatusText.Text = result.Message +
                                     (result.BackupDirectory is { } dir ? $"（备份：{dir}）" : "");
        AppServices.History.Append($"缓存重置：{result.Message}",
            result.Succeeded ? GuardEventLevel.Success : GuardEventLevel.Error);
        RefreshBackupInfo();
    }

    /// <summary>主题单选即时生效并持久化（与其他设置保持一致，无需再点"应用"）。</summary>
    private void Theme_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;

        var theme = ThemeDark.IsChecked == true ? "Dark" : ThemeLight.IsChecked == true ? "Light" : "Default";
        AppServices.Settings.Theme = theme;
        AppServices.Settings.Save();
        ApplyTheme(theme);
        AppServices.History.Append($"主题已切换：{theme}");
    }

    private void GuardEnabled_Toggled(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;

        AppServices.Settings.GuardEnabled = GuardSwitch.IsOn;
        AppServices.Settings.Save();

        var guard = AppServices.CreateGuardIfNeeded();
        if (GuardSwitch.IsOn) guard.Start();
        else guard.Stop();

        AppServices.History.Append($"守护已{(GuardSwitch.IsOn ? "启用" : "停用")}");
    }

    private void AutoStart_Toggled(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;

        AppServices.IsAutoStartEnabled = AutoStartSwitch.IsOn;
        AppServices.Settings.Save();
        AppServices.History.Append($"开机自启已{(AutoStartSwitch.IsOn ? "启用" : "停用")}");
    }

    public static void ApplyTheme(string theme)
    {
        if (App.RootElement is { } root)
            root.RequestedTheme = theme switch
            {
                "Light" => ElementTheme.Light,
                "Dark" => ElementTheme.Dark,
                _ => ElementTheme.Default
            };
    }



    private void RerunWizard_Click(object sender, RoutedEventArgs e)
    {
        AppServices.Settings.FirstRunDone = false;
        AppServices.Settings.Save();
        AppServices.History.Append("已重置首启引导标记并重新打开引导");
        if (App.Current is App app) app.ShowFirstRunWizardPublic();
    }
}