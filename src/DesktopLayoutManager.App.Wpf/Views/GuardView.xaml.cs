using System.Windows;
using System.Windows.Controls;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.App.Wpf.Views;

/// <summary>守护页（WPF 版）：参数即时生效 + 事件历史。</summary>
public partial class GuardView : UserControl
{
    public GuardView()
    {
        InitializeComponent();
        var s = AppServices.Settings;
        SamplesBox.Text = s.StabilitySamples.ToString();
        TimeoutBox.Text = s.StabilityTimeoutSeconds.ToString();
        RatioBox.Text = s.MinMatchRatio.ToString("0.00");
        DeviationBox.Text = s.MaxCountDeviation.ToString("0.00");
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => RefreshHistory();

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
            s.StabilitySamples = int.Parse(SamplesBox.Text);
            s.StabilityTimeoutSeconds = int.Parse(TimeoutBox.Text);
            s.MinMatchRatio = double.Parse(RatioBox.Text);
            s.MaxCountDeviation = double.Parse(DeviationBox.Text);
            s.Save();

            var guard = AppServices.Guard;
            bool wasRunning = guard?.IsRunning == true;
            if (wasRunning)
            {
                guard!.Stop();
                AppServices.CreateGuard();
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
