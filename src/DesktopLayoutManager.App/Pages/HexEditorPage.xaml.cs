using DesktopLayoutManager.App.Controls;
using DesktopLayoutManager.App.Services;
using DesktopLayoutManager.Core.Editing;
using DesktopLayoutManager.Core.IconLayouts;
using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.Core.Services;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;

namespace DesktopLayoutManager.App.Pages;

/// <summary>
///     字节编辑页（画布全屏）：载入 IconLayouts → 画布即桌面。
///     编辑会话状态（目标/一致/变更/撤销/应用）在 <see cref="LayoutEditorSession" />；本页只做渲染与事件转发。
/// </summary>
public sealed partial class HexEditorPage : Page
{
    private readonly IconImageService _icons;
    private LayoutEditorSession? _session;

    public HexEditorPage()
    {
        InitializeComponent();
        _icons = new IconImageService(DispatcherQueue);
        HexCanvas.IconDropped += OnIconDropped;
        HexCanvas.IconSwapRequested += OnIconSwapRequested;
        HexCanvas.RenameRequested += OnRenameRequested;
        SizeChanged += (_, _) => HexCanvas.FitToView();
    }

    // ---------- 载入与渲染 ----------

    private void Load_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _session = LayoutEditorSession.FromRegistry(AppServices.ShellBag, AppServices.Backup,
                AppServices.Desktop, new DesktopHiddenIcons(AppServices.Visibility));
            EmptyState.Visibility = Visibility.Collapsed;
            ApplyButton.IsEnabled = true;
            UndoApplyButton.IsEnabled = AppServices.Undo.Exists;
            RefreshAll();
            ShowStatus("已载入 IconLayouts。");
        }
        catch (Exception ex)
        {
            ShowStatus($"载入失败：{ex.Message}", true);
        }
    }

    private async void RefreshAll()
    {
        if (_session == null) return;

        UndoButton.IsEnabled = _session.UndoCount > 0;
        UndoButton.Content = _session.UndoCount > 0 ? $"撤销 (Ctrl+Z) ×{_session.UndoCount}" : "撤销 (Ctrl+Z)";
        GridBox.Text = _session.GridLabel;
        HexBox.Text = _session.Hex;
        HexCanvas.GridColumns = _session.GridColumns;
        HexCanvas.GridRows = _session.GridRows;
        HexCanvas.RealGeometry = _session.Geometry;

        var items = new List<IconCanvasItem>(_session.RecordCount);
        foreach (var cell in _session.Cells)
            items.Add(new IconCanvasItem(cell.Name, cell.Column, cell.Row,
                await _icons.GetIconAsync(cell.Name),
                cell.Missing && !cell.Hidden, cell.Dirty, cell.OutOfSync, cell.Hidden, cell.Key));

        InfoText.Text = _session.InfoText(items.Count(i => i.Icon != null));
        HexCanvas.Rebuild(items);
        HexCanvas.ZoomFactor = 1.0; // 编辑页默认 1:1，滚动查看，Ctrl+滚轮缩放
    }

    // ---------- 画布事件 ----------

    private void OnIconDropped(string name, int col, int row)
    {
        Run(session => session.Move(name, col, row), "设坐标失败");
    }

    private void OnIconSwapRequested(string name, int col, int row)
    {
        Run(session => session.Swap(name, col, row), "交换失败");
    }

    private void OnRenameRequested(string oldName, string newName)
    {
        Run(session => session.Rename(oldName, newName), "改名失败");
    }

    // ---------- 撤销 ----------

    private void Page_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        var ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(CoreVirtualKeyStates.Down);
        if (ctrl && e.Key == VirtualKey.Z)
        {
            Undo_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        Run(session => session.Undo(), "撤销失败");
    }

    // ---------- 按钮操作 ----------

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        Run(session => session.RenameAt(GetIndex(), NameBox.Text.Trim()), "改名失败");
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var name = string.IsNullOrWhiteSpace(NameBox.Text) ? $"新图标{DateTime.Now:HHmmss}.lnk" : NameBox.Text.Trim();
        Run(session => session.Add(name,
            int.TryParse(ColBox.Text, out var col) ? col : 0,
            int.TryParse(RowBox.Text, out var row) ? row : 0, out _), "添加失败");
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        Run(session => session.Remove(GetIndex()), "删除失败");
    }

    private void SetGrid_Click(object sender, RoutedEventArgs e)
    {
        Run(session =>
        {
            var parts = GridBox.Text.Split('x');
            return session.SetGrid(int.Parse(parts[0]), int.Parse(parts[1]));
        }, "设置网格失败");
    }

    private void EditRaw_Click(object sender, RoutedEventArgs e)
    {
        Run(session => session.EditRaw(HexBox.Text), "原始编辑失败");
    }

    private async void Write_Click(object sender, RoutedEventArgs e)
    {
        if (_session == null) return;

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "存档到注册表",
            Content =
                $"变更摘要：{_session.ChangeSummary()}\n\n将编辑后的字节写入注册表 IconLayouts（自动备份原值）。\n注意：仅作存档，Explorer 重启后可能覆盖，桌面更新请用「应用到桌面」。继续？",
            PrimaryButtonText = "存档",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        try
        {
            _session.SyncTargetsToBytes(); // 存档 = 当前编辑状态
            var backupDir = _session.WriteToRegistry();
            ShowStatus($"已写回 {_session.Bytes.Length} 字节；备份在 {backupDir}");
            AppServices.History.Append($"字节编辑写回注册表（{_session.Bytes.Length} 字节）", GuardEventLevel.Success);
        }
        catch (Exception ex)
        {
            ShowStatus($"写回失败：{ex.Message}", true);
        }
    }

    private void Fit_Click(object sender, RoutedEventArgs e)
    {
        HexCanvas.FitToView();
    }

    /// <summary>把编辑结果应用到桌面（按 PIDL 句柄批量定位，0 编辑幂等）。</summary>
    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_session == null) return;

        try
        {
            AppServices.Undo.Save(AppServices.Capture.Capture("撤销快照")); // 应用前保存撤销现场
            UndoApplyButton.IsEnabled = true;

            var report = _session.Apply();
            AppServices.History.Append(
                $"布局编辑应用：{report.Applied} 个图标到位，{report.Missing} 个缺失，{report.HiddenSkipped} 个隐藏跳过");
            ShowStatus($"已应用 {report.Applied} 个图标到桌面（缺失 {report.Missing}，隐藏 {report.HiddenSkipped} 个跳过）");
            RefreshAll();
        }
        catch (Exception ex)
        {
            ShowStatus($"应用失败：{ex.Message}", true);
        }
    }

    /// <summary>撤销上次应用（恢复应用前的桌面现场）。</summary>
    private void UndoApply_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var undo = AppServices.Undo.Load();
            if (undo == null) return;

            var result = AppServices.Restore.Restore(undo.Layout);
            AppServices.Undo.Clear();
            UndoApplyButton.IsEnabled = false;
            AppServices.History.Append($"已撤销上次应用：{result.RestoredCount} 个图标复位");
            ShowStatus($"已撤销应用（复位 {result.RestoredCount} 个图标）");
            RefreshAll();
        }
        catch (Exception ex)
        {
            ShowStatus($"撤销应用失败：{ex.Message}", true);
        }
    }

    // ---------- 辅助 ----------

    private int GetIndex()
    {
        if (!int.TryParse(IndexBox.Text, out var index)) throw new FormatException("索引必须为数字。");

        return index;
    }

    /// <summary>执行一步会话操作：成功后刷新画布并显示摘要，失败显示原因。</summary>
    private void Run(Func<LayoutEditorSession, EditorResult> op, string errorPrefix)
    {
        if (_session == null)
        {
            ShowStatus("请先载入 IconLayouts。", true);
            return;
        }

        try
        {
            var result = op(_session);
            RefreshAll();
            ShowStatus(result.Summary);
        }
        catch (Exception ex)
        {
            ShowStatus($"{errorPrefix}：{ex.Message}", true);
        }
    }

    private void ShowStatus(string text, bool isError = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = new SolidColorBrush(
            isError ? Color.FromArgb(255, 200, 60, 60) : Color.FromArgb(255, 16, 124, 16));
    }
}
