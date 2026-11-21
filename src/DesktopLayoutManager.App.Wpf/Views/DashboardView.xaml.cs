using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DesktopLayoutManager.Core.Display;
using DesktopLayoutManager.Core.Services;
using DesktopLayoutManager.Core.Model;

namespace DesktopLayoutManager.App.Wpf.Views;

/// <summary>概览页：守护状态、最近事件、采集/恢复/撤销、切换显示模式（WinUI 版移植）。</summary>
public partial class DashboardView : UserControl
{
    /// <summary>概览只放最近 5 条（级别配色 + 重复折叠）；完整历史在守护页。</summary>
    private sealed record RecentEventRow(string TimeText, string Message, string RepeatText, Brush LevelBrush);

    public DashboardView()
    {
        InitializeComponent();
        AppServices.CreateGuardIfNeeded();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        RefreshGuardStatus();
        RefreshEvents();
        AppServices.Guard!.Notified += _ =>
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                RefreshGuardStatus();
                RefreshEvents();
            }));
        };
    }

    private void RefreshGuardStatus()
    {
        var guard = AppServices.Guard;
        if (guard == null)
        {
            return;
        }

        GuardToggleButton.Content = guard.IsRunning ? "停止守护" : "启动守护";
        GuardStatusText.Text = guard.IsRunning ? "守护状态：运行中" : "守护状态：已停止";
        UndoButton.IsEnabled = AppServices.Undo.Exists;
    }

    private void RefreshEvents()
    {
        var history = AppServices.History.Load();
        RecentEventsList.ItemsSource = GuardHistoryView.Build(history, max: 5)
            .Select(r => new RecentEventRow(r.TimeText, r.Message, r.RepeatText,
                new SolidColorBrush(Color.FromArgb(r.Color.A, r.Color.R, r.Color.G, r.Color.B))))
            .ToList();
        GuardDetailText.Text = history.LastOrDefault()?.Message ?? "尚无事件";
    }

    private void OpenGuardPage_Click(object sender, RoutedEventArgs e) => MainWindow.Current?.NavigateTo("Guard");

    private void GuardToggle_Click(object sender, RoutedEventArgs e)
    {
        var guard = AppServices.Guard;
        if (guard == null)
        {
            return;
        }

        if (guard.IsRunning)
        {
            guard.Stop();
        }
        else
        {
            guard.Start();
        }

        RefreshGuardStatus();
    }

    private void Capture_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var snapshot = AppServices.Capture.Capture($"布局 {DateTime.Now:yyyy-MM-dd HH:mm}");
            AppServices.SnapshotStore.Save(snapshot);
            AppServices.History.Append($"手动采集：{snapshot.Layout.Icons.Count} 个图标", GuardEventLevel.Success);
            RefreshEvents();
        }
        catch (Exception ex)
        {
            AppServices.History.Append($"采集失败：{ex.Message}", GuardEventLevel.Error);
            RefreshEvents();
        }
    }

    private void RestoreLatest_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var latest = AppServices.SnapshotStore.List().FirstOrDefault();
            if (latest == null)
            {
                AppServices.History.Append("无可恢复布局：请先采集保存", GuardEventLevel.Warning);
                RefreshEvents();
                return;
            }

            AppServices.Undo.Save(AppServices.Capture.Capture("撤销快照"));
            var result = AppServices.Restore.Restore(latest.Layout);
            AppServices.History.Append($"已恢复「{latest.Name}」：{result.RestoredCount}/{result.CurrentIconCount} 个图标", GuardEventLevel.Success);
            RefreshGuardStatus();
            RefreshEvents();
        }
        catch (Exception ex)
        {
            AppServices.History.Append($"恢复失败：{ex.Message}", GuardEventLevel.Error);
            RefreshEvents();
        }
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var undo = AppServices.Undo.Load();
            if (undo == null)
            {
                return;
            }

            var result = AppServices.Restore.Restore(undo.Layout);
            AppServices.Undo.Clear();
            AppServices.History.Append($"已撤销恢复：{result.RestoredCount} 个图标", GuardEventLevel.Success);
            RefreshGuardStatus();
            RefreshEvents();
        }
        catch (Exception ex)
        {
            AppServices.History.Append($"撤销失败：{ex.Message}", GuardEventLevel.Error);
            RefreshEvents();
        }
    }

    private void SwitchMode_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (ModeCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string mode)
            {
                return;
            }

            var displayMode = mode switch
            {
                "internal" => DisplayMode.Internal,
                "clone" => DisplayMode.Clone,
                "extend" => DisplayMode.Extend,
                "external" => DisplayMode.External,
                _ => DisplayMode.Extend
            };

            var switcher = new DisplaySwitcher();
            switcher.Switch(displayMode, 8);

            var topology = LayoutCaptureService.BuildTopology(ScreenProbe.ReadScreens());
            var icons = AppServices.Desktop.ReadIcons();
            var grid = LayoutCaptureService.InferGrid(icons);
            var matched = AppServices.SnapshotStore.FindBestMatch(grid, topology, displayMode);
            if (matched != null)
            {
                var result = AppServices.Restore.Restore(matched.Layout);
                AppServices.History.Append($"模式切换后恢复「{matched.Name}」：{result.RestoredCount}/{result.CurrentIconCount}", GuardEventLevel.Success);
            }
            else
            {
                AppServices.History.Append("模式切换完成，无匹配快照", GuardEventLevel.Warning);
            }

            RefreshEvents();
        }
        catch (Exception ex)
        {
            AppServices.History.Append($"切换失败：{ex.Message}", GuardEventLevel.Error);
            RefreshEvents();
        }
    }
}
