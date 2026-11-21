using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DesktopLayoutManager.App.Wpf.Controls;
using DesktopLayoutManager.App.Wpf.Services;
using DesktopLayoutManager.Core.Editing;
using DesktopLayoutManager.Core.IconLayouts;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.App.Wpf.Views;

/// <summary>
///     布局编辑页（WPF 版）：载入 IconLayouts → 画布所见即所得 → 应用到桌面。
///     编辑会话状态在 <see cref="LayoutEditorSession" />；本页只做渲染与事件转发。
/// </summary>
public partial class HexEditorView : UserControl
{
    private readonly IconImageService _icons;
    private LayoutEditorSession? _session;

    public HexEditorView()
    {
        InitializeComponent();
        _icons = new IconImageService(Dispatcher);
        HexCanvas.IconDropped += OnIconDropped;
        HexCanvas.IconSwapRequested += OnIconSwapRequested;
        HexCanvas.RenameRequested += OnRenameRequested;
        Loaded += (_, _) => HexCanvas.FitToView();
    }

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
                IsMissing: cell.Missing && !cell.Hidden, IsDirty: cell.Dirty,
                OutOfSync: cell.OutOfSync, IsHidden: cell.Hidden, DisplayName: cell.Key));

        InfoText.Text = _session.InfoText(items.Count(i => i.Icon != null));
        HexCanvas.Rebuild(items);
        HexCanvas.ZoomFactor = 1.0;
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

    // ---------- 行内编辑 ----------

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        Run(session => session.RenameAt(GetIndex(), NameBox.Text), "改名失败");
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameBox.Text)) return;

        Run(session => session.Add(NameBox.Text,
            int.TryParse(ColBox.Text, out var col) ? col : 0,
            int.TryParse(RowBox.Text, out var row) ? row : 0, out _), "添加失败");
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        Run(session => session.Remove(GetIndex()), "删除失败");
    }

    private void SetGrid_Click(object sender, RoutedEventArgs e)
    {
        var parts = GridBox.Text.Split('x');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var cols) || !int.TryParse(parts[1], out var rows))
        {
            ShowStatus("网格格式应为 列x行", true);
            return;
        }

        Run(session => session.SetGrid(cols, rows), "网格设置失败");
    }

    // ---------- 应用 / 撤销 ----------

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_session == null) return;

        try
        {
            AppServices.Undo.Save(AppServices.Capture.Capture("撤销快照"));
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

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        Run(session => session.Undo(), "撤销失败");
    }

    // ---------- 高级 ----------

    private void EditRaw_Click(object sender, RoutedEventArgs e)
    {
        Run(session => session.EditRaw(HexBox.Text), "原始编辑失败");
    }

    private void Write_Click(object sender, RoutedEventArgs e)
    {
        if (_session == null) return;

        try
        {
            _session.SyncTargetsToBytes(); // 存档 = 当前编辑状态
            var backupDir = _session.WriteToRegistry();
            AppServices.History.Append($"已存档到注册表（备份：{backupDir}）", GuardEventLevel.Success);
            ShowStatus($"已存档到注册表（{_session.Bytes.Length} 字节，备份：{backupDir}）");
        }
        catch (Exception ex)
        {
            ShowStatus($"存档失败：{ex.Message}", true);
        }
    }

    /// <summary>Ctrl+Z 撤销快捷键（与 WinUI 版一致）。</summary>
    private void View_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Z && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            Undo_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void Fit_Click(object sender, RoutedEventArgs e)
    {
        HexCanvas.FitToView();
    }

    // ---------- 辅助 ----------

    private int GetIndex()
    {
        if (!int.TryParse(IndexBox.Text, out var index)) throw new FormatException("索引必须为数字。");

        return index;
    }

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
            isError ? Color.FromRgb(200, 60, 60) : Color.FromRgb(16, 124, 16));
    }
}
