using DesktopLayoutManager.Core.IconLayouts;
using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DesktopLayoutManager.App.Pages;

public sealed partial class HexEditorPage : Page
{
    private IconLayoutsEditor? _editor;

    public HexEditorPage()
    {
        InitializeComponent();
    }

    private void Load_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _editor = IconLayoutsEditor.FromRegistry(AppServices.ShellBag, AppServices.Backup);
            RefreshRecords();
            InfoText.Text = $"{_editor.Data.Records.Count} 条记录 · {_editor.Data.Coordinates.Count} 条坐标 · 网格 {_editor.Data.Grid?.Label ?? "?"}";
            GridBox.Text = _editor.Data.Grid?.Label.Replace("x", "x") ?? "";
            HexBox.Text = _editor.ToHex();
        }
        catch (Exception ex)
        {
            ShowStatus($"载入失败：{ex.Message}", true);
        }
    }

    private void RefreshRecords()
    {
        if (_editor == null)
        {
            return;
        }

        int rows = Math.Max(_editor.Data.Grid?.Rows ?? 0, 1);
        var coords = _editor.Data.Coordinates.ToDictionary(c => c.Index);
        RecordsList.ItemsSource = _editor.Data.Records.Select(r =>
        {
            coords.TryGetValue(r.Index, out var c);
            return new
            {
                r.Index,
                r.Name,
                Suffix = r.Suffix.Trim(),
                ColumnText = c.Index == r.Index ? ((int)Math.Round(c.X)).ToString() : "—",
                RowText = c.Index == r.Index ? c.RowOf(rows).ToString() : "—"
            };
        }).ToList();
    }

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
            var result = _editor!.RenameRecord(GetIndex(), NameBox.Text.Trim());
            AfterOp(result.Summary);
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
            var result = _editor!.SetCoordinate(GetIndex(), int.Parse(ColBox.Text), int.Parse(RowBox.Text));
            AfterOp(result.Summary);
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
            var result = _editor!.AddRecord(name, IconKind.Item,
                int.TryParse(ColBox.Text, out int col) ? col : 0,
                int.TryParse(RowBox.Text, out int row) ? row : 0);
            AfterOp(result.Summary);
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
            var result = _editor!.RemoveRecord(GetIndex());
            AfterOp(result.Summary);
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
            var result = _editor!.SetGrid(int.Parse(parts[0]), int.Parse(parts[1]));
            AfterOp(result.Summary);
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
            var result = _editor!.EditRaw(HexBox.Text);
            AfterOp(result.Summary);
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
        RefreshRecords();
        HexBox.Text = _editor!.ToHex();
        ShowStatus(summary);
    }

    private void ShowStatus(string text, bool isError = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(
            isError ? Windows.UI.Color.FromArgb(255, 200, 60, 60) : Windows.UI.Color.FromArgb(255, 16, 124, 16));
    }
}
