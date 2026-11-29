using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.App.Wpf.Views;

/// <summary>守护页（WPF 版）：参数即时生效 + 事件历史。</summary>
public partial class GuardView : UserControl
{
    /// <summary>历史列表行（级别色转成画刷，供 XAML 绑定）。</summary>
    private sealed record HistoryRow(string TimeText, string LevelText, string Message, string RepeatText, Brush LevelBrush);

    public GuardView()
    {
        InitializeComponent();
        var s = AppServices.Settings;
        SamplesBox.Text = s.StabilitySamples.ToString();
        TimeoutBox.Text = s.StabilityTimeoutSeconds.ToString();
        RatioBox.Text = s.MinMatchRatio.ToString("0.00");
        DeviationBox.Text = s.MaxCountDeviation.ToString("0.00");
        PollBox.Text = s.GuardPollSeconds.ToString();
        DriftCheckBox.IsChecked = s.GuardDriftCheck;
        DriftRatioBox.Text = Math.Round(s.GuardDriftRatio * 100).ToString("0");
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => RefreshHistory();

    private void RefreshHistory()
    {
        string? level = (LevelFilterCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        GuardEventLevel? filter = string.IsNullOrEmpty(level) ? null : (GuardEventLevel)Enum.Parse(typeof(GuardEventLevel), level);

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
            s.StabilitySamples = int.Parse(SamplesBox.Text);
            s.StabilityTimeoutSeconds = int.Parse(TimeoutBox.Text);
            s.MinMatchRatio = double.Parse(RatioBox.Text);
            s.MaxCountDeviation = double.Parse(DeviationBox.Text);
            s.GuardPollSeconds = int.Parse(PollBox.Text);
            s.GuardDriftCheck = DriftCheckBox.IsChecked == true;
            s.GuardDriftRatio = double.Parse(DriftRatioBox.Text) / 100.0;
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
            ShowStatus(wasRunning ? "参数已保存，守护已按新参数重启。" : "参数已保存，守护未运行。");
        }
        catch (Exception ex)
        {
            AppServices.History.Append($"保存参数失败：{ex.Message}", GuardEventLevel.Error);
            ShowStatus($"保存失败：{ex.Message}");
        }
    }

    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        if (AppServices.History.Load().Count == 0)
        {
            ShowStatus("历史已经是空的。");
            return;
        }

        var result = System.Windows.MessageBox.Show(
            System.Windows.Window.GetWindow(this),
            "将删除全部守护事件记录，无法恢复。布局快照与备份不受影响。",
            "清空守护历史",
            System.Windows.MessageBoxButton.OKCancel,
            System.Windows.MessageBoxImage.Warning,
            System.Windows.MessageBoxResult.Cancel);

        if (result != System.Windows.MessageBoxResult.OK) return;

        AppServices.History.Clear();
        RefreshHistory();
        ShowStatus("守护历史已清空。");
    }

    private void ShowStatus(string text)
    {
        StatusText.Text = text;
    }
}
