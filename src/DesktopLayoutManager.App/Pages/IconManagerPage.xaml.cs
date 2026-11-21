using System.Collections.ObjectModel;
using System.ComponentModel;
using Windows.UI;
using DesktopLayoutManager.App.Services;
using DesktopLayoutManager.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;

namespace DesktopLayoutManager.App.Pages;

/// <summary>图标管理列表行。</summary>
public sealed class IconManagerRow : INotifyPropertyChanged
{
    private ImageSource? _icon;
    public string Name { get; init; } = "";
    public string FullPath { get; init; } = "";
    public bool IsHidden { get; init; }
    public string GroupName { get; init; } = "";

    public ImageSource? Icon
    {
        get => _icon;
        set
        {
            _icon = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon)));
        }
    }

    public string StateText => IsHidden ? "已隐藏" : "";

    public Brush StateColor => IsHidden
        ? new SolidColorBrush(Color.FromArgb(255, 150, 150, 150))
        : new SolidColorBrush(Color.FromArgb(255, 16, 124, 16));

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
///     图标管理页：扫描桌面（含隐藏属性）→ 列表；批量 attrib ±h 隐藏/显示（ItemPos 位置保护 + 刷新）；
///     分组 CRUD 与按组批量选择（分组仅供批量显隐的快捷选择）。
/// </summary>
public sealed partial class IconManagerPage : Page
{
    private const string AllFilterId = "__all__";
    private const string UngroupedFilterId = "__ungrouped__";

    /// <summary>分组下拉项：Id 是内部标识，Label 是显示文本（哨兵值不出现在界面上）。</summary>
    private sealed record GroupFilter(string Id, string Label)
    {
        public override string ToString() => Label;
    }
    private readonly List<IconManagerRow> _allRows = [];
    private readonly ObservableCollection<IconManagerRow> Rows = [];

    private readonly IconImageService _icons;

    public IconManagerPage()
    {
        InitializeComponent();
        _icons = new IconImageService(DispatcherQueue);
        IconList.ItemsSource = Rows;
        Loaded += (_, _) => RefreshAll();
    }

    // ---------- 数据 ----------

    private void RefreshAll()
    {
        _allRows.Clear();
        var items = AppServices.Visibility.Scan();
        foreach (var item in items)
        {
            var groupId = AppServices.Groups.GroupOf(NameNormalizer.Normalize(item.Name));
            _allRows.Add(new IconManagerRow
            {
                Name = item.Name,
                FullPath = item.FullPath,
                IsHidden = item.IsHidden,
                GroupName = AppServices.Groups.GroupName(groupId) ?? ""
            });
        }

        // 异步补图标（缓存命中即时，缺失异步加载）
        _ = LoadIconsAsync(items);

        RefreshGroupCombo();
        ApplyFilter();
    }

    /// <summary>搜索过滤：只影响列表展示，批量操作仍作用于当前可见/选中的行。</summary>
    private void ApplyFilter()
    {
        if (StatusText is null) return; // 初始化期间 TextChanged 先于控件就绪

        var query = SearchBox?.Text?.Trim() ?? "";
        Rows.Clear();
        foreach (var row in _allRows)
            if (query.Length == 0 || row.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);

        UpdateStatus();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private async Task LoadIconsAsync(IReadOnlyList<IconVisibilityService.DesktopItemInfo> items)
    {
        foreach (var item in items)
        {
            var image = await _icons.GetIconAsync(item.Name);
            if (image == null) continue;

            var row = _allRows.FirstOrDefault(r =>
                string.Equals(r.FullPath, item.FullPath, StringComparison.OrdinalIgnoreCase));
            if (row != null) row.Icon = image;
        }
    }

    private void RefreshGroupCombo()
    {
        var currentId = (GroupCombo.SelectedItem as GroupFilter)?.Id ?? AllFilterId;
        var filters = new List<GroupFilter> { new(AllFilterId, "全部图标"), new(UngroupedFilterId, "未分组") };
        filters.AddRange(AppServices.Groups.Groups.Select(g => new GroupFilter(g.Id, g.Name)));

        GroupCombo.Items.Clear();
        foreach (var filter in filters) GroupCombo.Items.Add(filter);
        GroupCombo.SelectedItem = filters.FirstOrDefault(f => f.Id == currentId) ?? filters[0];
    }

    private string? CurrentGroupId()
    {
        var selected = GroupCombo.SelectedItem as GroupFilter;
        if (selected == null || selected.Id == AllFilterId || selected.Id == UngroupedFilterId) return null;

        return selected.Id;
    }

    private bool CurrentFilterIncludes(IconManagerRow row)
    {
        var selected = GroupCombo.SelectedItem as GroupFilter;
        if (selected == null || selected.Id == AllFilterId) return true;

        if (selected.Id == UngroupedFilterId) return row.GroupName.Length == 0;

        return row.GroupName == selected.Label;
    }

    // ---------- 选择 ----------

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        IconList.SelectAll();
    }

    private void SelectInverse_Click(object sender, RoutedEventArgs e)
    {
        var current = IconList.SelectedItems.Cast<IconManagerRow>().ToHashSet();
        IconList.SelectAll();
        foreach (var row in current)
        {
            var index = Rows.IndexOf(row);
            if (index >= 0) IconList.DeselectRange(new ItemIndexRange(index, 1));
        }
    }

    private void SelectGroup_Click(object sender, RoutedEventArgs e)
    {
        var groupId = CurrentGroupId();
        IconList.DeselectRange(new ItemIndexRange(0, (uint)Rows.Count));
        for (var i = 0; i < Rows.Count; i++)
        {
            var include = groupId == null
                ? CurrentFilterIncludes(Rows[i])
                : AppServices.Groups.GroupOf(NameNormalizer.Normalize(Rows[i].Name)) == groupId;
            if (include) IconList.SelectRange(new ItemIndexRange(i, 1));
        }

        UpdateStatus();
    }

    private void IconList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        StatusText.Text =
            $"共 {_allRows.Count} 个图标 · 显示 {Rows.Count} 个 · 隐藏 {_allRows.Count(r => r.IsHidden)} 个 · 选中 {IconList.SelectedItems.Count} 个";
    }

    // ---------- 显隐操作 ----------

    private async void Hide_Click(object sender, RoutedEventArgs e)
    {
        var selected = IconList.SelectedItems.Cast<IconManagerRow>().ToList();
        if (selected.Count == 0)
        {
            ShowStatus("请先选择要隐藏的图标");
            return;
        }

        var dialog = new ContentDialog
        {
            Title = "确认隐藏",
            Content = $"将隐藏选中的 {selected.Count} 个图标（修改文件隐藏属性，可在本页恢复）。\n\n隐藏前会自动保存位置，显示时还原。",
            PrimaryButtonText = "隐藏",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        var result = AppServices.Visibility.Hide(selected.Select(r => r.FullPath).ToList());
        AppServices.History.Append($"图标管理：隐藏 {result.Success} 个" + (result.Failed.Count > 0
            ? $"，失败 {result.Failed.Count}（{string.Join("；", result.Failed.Take(3))}）"
            : ""));
        ShowStatus($"已隐藏 {result.Success} 个图标" + (result.Failed.Count > 0 ? $"，失败 {result.Failed.Count} 个" : "") +
                   "。若布局编辑页已打开，请重新载入以同步显示。");
        RefreshAll();
    }

    private async void Show_Click(object sender, RoutedEventArgs e)
    {
        var selected = IconList.SelectedItems.Cast<IconManagerRow>().ToList();
        if (selected.Count == 0)
        {
            ShowStatus("请先选择要显示的图标");
            return;
        }

        var result = AppServices.Visibility.Show(selected.Select(r => r.FullPath).ToList());
        AppServices.History.Append($"图标管理：显示 {result.Success} 个" + (result.Failed.Count > 0
            ? $"，失败 {result.Failed.Count}（{string.Join("；", result.Failed.Take(3))}）"
            : ""));
        ShowStatus($"已显示 {result.Success} 个图标（位置已还原）" +
                   (result.Failed.Count > 0 ? $"，失败 {result.Failed.Count} 个" : "") + "。若布局编辑页已打开，请重新载入以同步显示。");
        RefreshAll();
    }

    // ---------- 分组 ----------

    private async void CreateGroup_Click(object sender, RoutedEventArgs e)
    {
        var nameBox = new TextBox { PlaceholderText = "分组名称，如：工作" };
        var dialog = new ContentDialog
        {
            Title = "新建分组",
            Content = nameBox,
            PrimaryButtonText = "创建",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        try
        {
            AppServices.Groups.Create(nameBox.Text);
            ShowStatus($"已创建分组“{nameBox.Text.Trim()}”");
            RefreshGroupCombo();
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message, true);
        }
    }

    private async void RenameGroup_Click(object sender, RoutedEventArgs e)
    {
        var groupId = CurrentGroupId();
        if (groupId == null)
        {
            ShowStatus("请先在分组下拉框选择要重命名的分组");
            return;
        }

        var nameBox = new TextBox { Text = AppServices.Groups.GroupName(groupId) ?? "" };
        var dialog = new ContentDialog
        {
            Title = "重命名分组",
            Content = nameBox,
            PrimaryButtonText = "重命名",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        try
        {
            AppServices.Groups.Rename(groupId, nameBox.Text);
            ShowStatus($"已重命名分组为“{nameBox.Text.Trim()}”");
            RefreshGroupCombo();
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message, true);
        }
    }

    private async void DeleteGroup_Click(object sender, RoutedEventArgs e)
    {
        var groupId = CurrentGroupId();
        if (groupId == null)
        {
            ShowStatus("请先在分组下拉框选择要删除的分组");
            return;
        }

        var dialog = new ContentDialog
        {
            Title = "确认删除分组",
            Content = $"确定删除分组“{AppServices.Groups.GroupName(groupId)}”吗？组内图标不会被删除，仅移出分组。",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        AppServices.Groups.Delete(groupId);
        ShowStatus("已删除分组");
        RefreshGroupCombo();
    }

    private void AssignToGroup_Click(object sender, RoutedEventArgs e)
    {
        var groupId = CurrentGroupId();
        if (groupId == null)
        {
            ShowStatus("请先在分组下拉框选择目标分组（“全部/未分组”不是分组）", true);
            return;
        }

        var selected = IconList.SelectedItems.Cast<IconManagerRow>().ToList();
        if (selected.Count == 0)
        {
            ShowStatus("请先选择要分配的图标");
            return;
        }

        foreach (var row in selected) AppServices.Groups.Assign(NameNormalizer.Normalize(row.Name), groupId);

        ShowStatus($"已把 {selected.Count} 个图标移入分组“{AppServices.Groups.GroupName(groupId)}”");
        RefreshAll();
    }

    private void UnassignGroup_Click(object sender, RoutedEventArgs e)
    {
        var selected = IconList.SelectedItems.Cast<IconManagerRow>().ToList();
        if (selected.Count == 0)
        {
            ShowStatus("请先选择要移出分组的图标");
            return;
        }

        foreach (var row in selected) AppServices.Groups.Assign(NameNormalizer.Normalize(row.Name), null);

        ShowStatus($"已把 {selected.Count} 个图标移出分组");
        RefreshAll();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        RefreshAll();
    }

    private void GroupCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateStatus();
    }

    private void ShowStatus(string text, bool isError = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = new SolidColorBrush(
            isError ? Color.FromArgb(255, 200, 60, 60) : Color.FromArgb(255, 16, 124, 16));
    }
}