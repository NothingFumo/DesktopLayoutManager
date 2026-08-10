using System.Windows;
using System.Windows.Controls;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.App.Wpf.Views;

/// <summary>设置页（WPF 版）。</summary>
public partial class SettingsView : UserControl
{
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
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
    }

    private void ApplyTheme_Click(object sender, RoutedEventArgs e)
    {
        string theme = ThemeDark.IsChecked == true ? "Dark" : ThemeLight.IsChecked == true ? "Light" : "Default";
        AppServices.Settings.Theme = theme;
        AppServices.Settings.Save();
        ApplyTheme(theme);
        AppServices.History.Append($"主题已切换：{theme}");
    }

    public static void ApplyTheme(string theme)
    {
        var resources = Application.Current?.Resources;
        if (resources == null)
        {
            return;
        }

        // ModernWpf 主题切换
        resources["RequestedTheme"] = theme switch
        {
            "Light" => 0,
            "Dark" => 1,
            _ => -1
        };
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var s = AppServices.Settings;
        s.GuardEnabled = GuardSwitch.IsChecked == true;
        s.Save();
        AppServices.IsAutoStartEnabled = AutoStartSwitch.IsChecked == true;
        AppServices.History.Append($"设置已保存（守护{(GuardSwitch.IsChecked == true ? "启用" : "停用")}）", GuardEventLevel.Success);
    }

    private void RerunWizard_Click(object sender, RoutedEventArgs e)
    {
        AppServices.Settings.FirstRunDone = false;
        AppServices.Settings.Save();
        AppServices.History.Append("已重置首启引导标记");
        MessageBox.Show("首启引导标记已重置。下次启动时将显示引导。", "已重置", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
