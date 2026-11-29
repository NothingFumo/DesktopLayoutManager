using DesktopLayoutManager.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace DesktopLayoutManager.App.Pages;

public sealed partial class GuardPage : Page
{
    /// <summary>历史列表行（级别色转成画刷，供 XAML 绑定）。</summary>
    private sealed record HistoryRow(string TimeText, string LevelText, string Message, string RepeatText, Brush LevelBrush);

    public GuardPage()
    {
        InitializeComponent();
        var s = AppServices.Settings;
        SamplesBox.Value = s.StabilitySamples;
        TimeoutBox.Value = s.StabilityTimeoutSeconds;
        RatioBox.Value = s.MinMatchRatio;
        DeviationBox.Value = s.MaxCountDeviation;
        PollBox.Value = s.GuardPollSeconds;
        DriftCheckBox.IsChecked = s.GuardDriftCheck;
        DriftRatioBox.Value = Math.Round(s.GuardDriftRatio * 100);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        RefreshHistory();
    }

    private void RefreshHistory()
    {
        var level = (LevelFilterCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        GuardEventLevel? filter = string.IsNullOrEmpty(level) ? null : Enum.Parse<GuardEventLevel>(level);

        HistoryList.ItemsSource = GuardHistoryView.Build(AppServices.History.Load(), filter)
            .Select(r => new HistoryRow(r.TimeText, r.LevelText, r.Message, r.RepeatText,
                new SolidColorBrush(Color.FromArgb(r.Color.A, r.Color.R, r.Color.G, r.Color.B))))
            .ToList();
    }

    private void LevelFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (HistoryList != null) RefreshHistory();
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
            s.GuardPollSeconds = (int)PollBox.Value;
            s.GuardDriftCheck = DriftCheckBox.IsChecked == true;
            s.GuardDriftRatio = DriftRatioBox.Value / 100.0;
            s.Save();

            // 运行中的守护用新参数重启（参数即时生效，避免"保存了但不生效"陷阱）
            var guard = AppServices.Guard;
            var wasRunning = guard?.IsRunning == true;
            if (wasRunning)
            {
                guard!.Stop();
                AppServices.CreateGuard(); // 新参数重建（CreateGuard 读取 Settings）
                AppServices.Guard?.Start();
            }

            AppServices.History.Append(wasRunning
                ? "守护参数已保存并重启守护"
                : "守护参数已保存（守护未运行，下次启动生效）", GuardEventLevel.Success);
            ShowStatus(wasRunning ? "参数已保存，守护已按新参数重启。" : "参数已保存，守护未运行。");
        }
        catch (Exception ex)
        {
            AppServices.History.Append($"保存参数失败：{ex.Message}", GuardEventLevel.Error);
            ShowStatus($"保存失败：{ex.Message}");
        }
    }

    private async void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        if (AppServices.History.Load().Count == 0)
        {
            ShowStatus("历史已经是空的。");
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "清空守护历史",
            Content = "将删除全部守护事件记录，无法恢复。布局快照与备份不受影响。",
            PrimaryButtonText = "清空",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        AppServices.History.Clear();
        RefreshHistory();
        ShowStatus("守护历史已清空。");
    }

    private void ShowStatus(string text)
    {
        StatusText.Text = text;
    }
}
