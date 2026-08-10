using DesktopLayoutManager.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DesktopLayoutManager.App.Pages;

public sealed partial class SettingsPage : Page
{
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
        if (App.RootElement is { } root)
        {
            root.RequestedTheme = theme switch
            {
                "Light" => ElementTheme.Light,
                "Dark" => ElementTheme.Dark,
                _ => ElementTheme.Default
            };
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var s = AppServices.Settings;
        s.GuardEnabled = GuardSwitch.IsOn;
        s.Save();
        AppServices.IsAutoStartEnabled = AutoStartSwitch.IsOn;
        AppServices.History.Append($"设置已保存（守护{(GuardSwitch.IsOn ? "启用" : "停用")}）", GuardEventLevel.Success);
    }

    private void RerunWizard_Click(object sender, RoutedEventArgs e)
    {
        AppServices.Settings.FirstRunDone = false;
        AppServices.Settings.Save();
        AppServices.History.Append("已重置首启引导标记并重新打开引导");
        if (App.Current is App app)
        {
            app.ShowFirstRunWizardPublic();
        }
    }
}
