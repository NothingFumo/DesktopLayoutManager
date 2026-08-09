using System.Collections.ObjectModel;
using DesktopLayoutManager.App.Controls;
using DesktopLayoutManager.App.Services;
using DesktopLayoutManager.Core.IconLayouts;
using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace DesktopLayoutManager.App.Pages;

public sealed partial class HexEditorPage : Page
{
    private sealed record EditorRow(int Index, string Name, string ColumnText, string RowText);

    private readonly IconImageService _icons;
    private readonly ObservableCollection<EditorRow> _rows = [];
    private IconLayoutsEditor? _editor;

    public HexEditorPage()
    {
    _icons = new IconImageService(DispatcherQueue);
        InitializeComponent();
        RecordsList.ItemsSource = _rows;
        HexCanvas.IconDropped += OnHexIconDropped;
        HexCanvas.RenameRequested += OnHexRenameRequested;
        SizeChanged += (_, _) => HexCanvas.FitToView();
    }

    private void Load_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _editor = IconLayoutsEditor.FromRegistry(AppServices.ShellBag, AppServices.Backup);
            _editor.ClearUndo();
            RefreshAll();
        }
        catch (Exception ex)
        {
            ShowStatus($"载入失败：{ex.Message}", true);
        }
    }

    private async void RefreshAll()
    {
        if (_editor == null)
        {
            return;
        }

        UndoButton.IsEnabled = _editor.UndoCount > 0;
        UndoButton.Content = _editor.UndoCount > 0 ? $"撤销 (Ctrl+Z) ×{_editor.UndoCount}" : "撤销 (Ctrl+Z)";

        int rows = Math.Max(_editor.Data.Grid?.Rows ?? 0, 1);
        var coords = _editor.Data.Coordinates.ToDictionary(c => c.Index);

        _rows.Clear();
        foreach (var r in _editor.Data.Records)
        {
            coords.TryGetValue(r.Index, out var c);
            _rows.Add(new EditorRow(r.Index, r.Name,
                c.Index == r.Index ? ((int)Math.Round(c.X)).ToString() : "—",
                c.Index == r.Index ? c.RowOf(rows).ToString() : "—"));
        }

        InfoText.Text = $"{_editor.Data.Records.Count} 条记录 · 网格 {_editor.Data.Grid?.Label ?? "?"}";
        GridBox.Text = _editor.Data.Grid?.Label.Replace("x", "x") ?? "";
        HexBox.Text = _editor.ToHex();

        // 画布
        HexCanvas.GridColumns = Math.Max(_editor.Data.Grid?.Columns ?? 0, 1);
        HexCanvas.GridRows = Math.Max(rows, 1);
        var items = new List<IconCanvasItem>(_editor.Data.Records.Count);
        foreach (var r in _editor.Data.Records)
        {
            coords.TryGetValue(r.Index, out var c);
            var image = await _icons.GetIconAsync(r.Name);
            items.Add(new IconCanvasItem(r.Name,
                c.Index == r.Index ? (int)Math.Round(c.X) : 0,
                c.Index == r.Index ? c.RowOf(rows) : 0,
                image));
        }

        HexCanvas.Rebuild(items);
        HexCanvas.FitToView();
    }

    // ---------- 画布拖拽/改名 ----------

    private void OnHexIconDropped(string name, int col, int row)
    {
        if (_editor == null)
        {
            return;
        }

        try
        {
            int index = _editor.Data.Records.ToList().FindIndex(r => r.Name == name);
            if (index >= 0)
            {
                AfterOp(_editor.SetCoordinate(index, col, row).Summary);
            }
        }
        catch (Exception ex)
        {
            ShowStatus($"设坐标失败：{ex.Message}", true);
        }
    }

    private void OnHexRenameRequested(string oldName, string newName)
    {
        if (_editor == null)
        {
            return;
        }

        try
        {
            int index = _editor.Data.Records.ToList().FindIndex(r => r.Name == oldName);
            if (index >= 0)
            {
                AfterOp(_editor.RenameRecord(index, newName).Summary);
            }
        }
        catch (Exception ex)
        {
            ShowStatus($"改名失败：{ex.Message}", true);
        }
    }

    // ---------- 排序拖拽 ----------

    private void RecordsList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        if (_editor == null || args.Items.FirstOrDefault() is not EditorRow moved)
        {
            return;
        }

        try
        {
            int newIndex = _rows.IndexOf(moved);
            int oldIndex = moved.Index;
            if (oldIndex != newIndex)
            {
                AfterOp(_editor.MoveRecord(oldIndex, newIndex).Summary);
            }
        }
        catch (Exception ex)
        {
            ShowStatus($"移动失败：{ex.Message}", true);
            RefreshAll();
        }
    }

    // ---------- 撤销 ----------

    private void Page_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        var state = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control);
        bool ctrl = state.HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (ctrl && e.Key == VirtualKey.Z)
        {
            Undo_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (_editor == null || _editor.UndoCount == 0)
        {
            return;
        }

        try
        {
            var result = _editor.Undo();
            AfterOp(result.Summary);
        }
        catch (Exception ex)
        {
            ShowStatus($"撤销失败：{ex.Message}", true);
        }
    }

    // ---------- 按钮操作 ----------

    private int GetIndex()
    {
        if (!int.TryParse(IndexBox.Text, out int index))
        {
            throw new FormatException("索引必须为数字。");
        }

        return index;
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            RequireEditor();
            AfterOp(_editor!.RenameRecord(GetIndex(), NameBox.Text.Trim()).Summary);
        }
        catch (Exception ex)
        {
            ShowStatus($"改名失败：{ex.Message}", true);
        }
    }

    private void SetCoord_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            RequireEditor();
            AfterOp(_editor!.SetCoordinate(GetIndex(), int.Parse(ColBox.Text), int.Parse(RowBox.Text)).Summary);
        }
        catch (Exception ex)
        {
            ShowStatus($"设坐标失败：{ex.Message}", true);
        }
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            RequireEditor();
            var name = string.IsNullOrWhiteSpace(NameBox.Text) ? $"新图标{DateTime.Now:HHmmss}.lnk" : NameBox.Text.Trim();
            AfterOp(_editor!.AddRecord(name, IconKind.Item,
                int.TryParse(ColBox.Text, out int col) ? col : 0,
                int.TryParse(RowBox.Text, out int row) ? row : 0).Summary);
        }
        catch (Exception ex)
        {
            ShowStatus($"添加失败：{ex.Message}", true);
        }
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            RequireEditor();
            AfterOp(_editor!.RemoveRecord(GetIndex()).Summary);
        }
        catch (Exception ex)
        {
            ShowStatus($"删除失败：{ex.Message}", true);
        }
    }

    private void SetGrid_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            RequireEditor();
            var parts = GridBox.Text.Split('x');
            AfterOp(_editor!.SetGrid(int.Parse(parts[0]), int.Parse(parts[1])).Summary);
        }
        catch (Exception ex)
        {
            ShowStatus($"设置网格失败：{ex.Message}", true);
        }
    }

    private void EditRaw_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            RequireEditor();
            AfterOp(_editor!.EditRaw(HexBox.Text).Summary);
        }
        catch (Exception ex)
        {
            ShowStatus($"原始编辑失败：{ex.Message}", true);
        }
    }

    private async void Write_Click(object sender, RoutedEventArgs e)
    {
        if (_editor == null)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "实验性写入",
            Content = "将把编辑后的字节写回注册表 IconLayouts（自动备份原值）。\n该格式未公开，Explorer 可能忽略或覆盖写回值。继续？",
            PrimaryButtonText = "写回",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        try
        {
            string backupDir = _editor.WriteToRegistry();
            ShowStatus($"已写回 {_editor.Bytes.Length} 字节；备份在 {backupDir}");
            AppServices.History.Append($"字节编辑写回注册表（{_editor.Bytes.Length} 字节）", GuardEventLevel.Success);
        }
        catch (Exception ex)
        {
            ShowStatus($"写回失败：{ex.Message}", true);
        }
    }

    private void RequireEditor()
    {
        if (_editor == null)
        {
            throw new InvalidOperationException("请先载入 IconLayouts。");
        }
    }

    private void AfterOp(string summary)
    {
        RefreshAll();
        ShowStatus(summary);
    }

    private void ShowStatus(string text, bool isError = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(
            isError ? Windows.UI.Color.FromArgb(255, 200, 60, 60) : Windows.UI.Color.FromArgb(255, 16, 124, 16));
    }
}
