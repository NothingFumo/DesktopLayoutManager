using DesktopLayoutManager.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DesktopLayoutManager.App.Pages;

public sealed partial class GuardPage : Page
{
    public GuardPage()
    {
        InitializeComponent();
        var s = AppServices.Settings;
        SamplesBox.Value = s.StabilitySamples;
        TimeoutBox.Value = s.StabilityTimeoutSeconds;
        RatioBox.Value = s.MinMatchRatio;
        DeviationBox.Value = s.MaxCountDeviation;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        RefreshHistory();
    }

    private void RefreshHistory()
    {
        HistoryList.ItemsSource = AppServices.History.Load()
            .OrderByDescending(x => x.Time)
            .Select(x => new
            {
                TimeText = x.Time.ToString("yyyy-MM-dd HH:mm:ss"),
                LevelText = x.Level switch
                {
                    GuardEventLevel.Success => "成功",
                    GuardEventLevel.Warning => "警告",
                    GuardEventLevel.Error => "错误",
                    _ => "信息"
                },
                x.Message
            }).ToList();
    }

    private void SaveParams_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var s = AppServices.Settings;
            s.StabilitySamples = (int)SamplesBox.Value;
            s.StabilityTimeoutSeconds = (int)TimeoutBox.Value;
            s.MinMatchRatio = RatioBox.Value;
            s.MaxCountDeviation = DeviationBox.Value;
            s.Save();

            // 运行中的守护用新参数重启（参数即时生效，避免"保存了但不生效"陷阱）
            var guard = AppServices.Guard;
            bool wasRunning = guard?.IsRunning == true;
            if (wasRunning)
            {
                guard!.Stop();
                AppServices.CreateGuard(); // 新参数重建（CreateGuard 读取 Settings）
                AppServices.Guard?.Start();
            }

            AppServices.History.Append(wasRunning
                ? "守护参数已保存并重启守护"
                : "守护参数已保存（守护未运行，下次启动生效）", GuardEventLevel.Success);
        }
        catch (Exception ex)
        {
            AppServices.History.Append($"保存参数失败：{ex.Message}", GuardEventLevel.Error);
        }
    }

    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        AppServices.History.Clear();
        RefreshHistory();
    }
}
