using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DesktopLayoutManager.App.Wpf.Services;
using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.App.Wpf.Views;

/// <summary>图标管理页（WPF 版）：显隐 + 分组 + 批量操作。</summary>
public partial class IconsView : UserControl
{
    public sealed class IconRow : System.ComponentModel.INotifyPropertyChanged
    {
        public string Name { get; init; } = "";
        public string FullPath { get; init; } = "";
        public bool IsHidden { get; init; }
        public string GroupName { get; init; } = "";

        private ImageSource? _icon;
        public ImageSource? Icon
        {
            get => _icon;
            set
            {
                _icon = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Icon)));
            }
        }

        public string StateText => IsHidden ? "已隐藏" : "";
        public Brush StateColor => IsHidden
            ? new SolidColorBrush(Color.FromRgb(150, 150, 150))
            : new SolidColorBrush(Color.FromRgb(16, 124, 16));

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    private const string AllFilterId = "__all__";
    private const string UngroupedFilterId = "__ungrouped__";

    /// <summary>分组下拉项：Id 是内部标识，Label 是显示文本（哨兵值不出现在界面上）。</summary>
    private sealed record GroupFilter(string Id, string Label)
    {
        public override string ToString() => Label;
    }

    private readonly IconImageService _icons;
    private readonly List<IconRow> _allRows = [];
    private readonly ObservableCollection<IconRow> Rows = [];

    public IconsView()
    {
        InitializeComponent();
        _icons = new IconImageService(Dispatcher);
        IconList.ItemsSource = Rows;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => RefreshAll();

    private void RefreshAll()
    {
        _allRows.Clear();
        var items = AppServices.Visibility.Scan();
        foreach (var item in items)
        {
            string groupId = AppServices.Groups.GroupOf(NameNormalizer.Normalize(item.Name));
            _allRows.Add(new IconRow
            {
                Name = item.Name,
                FullPath = item.FullPath,
                IsHidden = item.IsHidden,
                GroupName = AppServices.Groups.GroupName(groupId) ?? ""
            });
        }

        _ = LoadIconsAsync(items);
        RefreshGroupCombo();
        ApplyFilter();
    }

    /// <summary>搜索过滤：只影响列表展示，批量操作仍作用于当前可见/选中的行。</summary>
    private void ApplyFilter()
    {
        if (StatusText == null || SearchBox == null) return; // 初始化期间 TextChanged 先于控件就绪

        string query = SearchBox.Text.Trim();
        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (query.Length == 0 || row.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                Rows.Add(row);
            }
        }

        UpdateStatus();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private async Task LoadIconsAsync(IReadOnlyList<IconVisibilityService.DesktopItemInfo> items)
    {
        foreach (var item in items)
        {
            var image = await _icons.GetIconAsync(item.Name);
            if (image == null)
            {
                continue;
            }

            var row = _allRows.FirstOrDefault(r => string.Equals(r.FullPath, item.FullPath, StringComparison.OrdinalIgnoreCase));
            if (row != null)
            {
                row.Icon = image;
            }
        }
    }

    private void RefreshGroupCombo()
    {
        string currentId = (GroupCombo.SelectedItem as GroupFilter)?.Id ?? AllFilterId;
        var filters = new List<GroupFilter> { new(AllFilterId, "全部图标"), new(UngroupedFilterId, "未分组") };
        filters.AddRange(AppServices.Groups.Groups.Select(g => new GroupFilter(g.Id, g.Name)));

        GroupCombo.Items.Clear();
        foreach (var filter in filters)
        {
            GroupCombo.Items.Add(filter);
        }

        GroupCombo.SelectedItem = filters.FirstOrDefault(f => f.Id == currentId) ?? filters[0];
    }

    private string? CurrentGroupId()
    {
        var selected = GroupCombo.SelectedItem as GroupFilter;
        if (selected == null || selected.Id == AllFilterId || selected.Id == UngroupedFilterId)
        {
            return null;
        }

        return selected.Id;
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e) => IconList.SelectAll();

    private void SelectInverse_Click(object sender, RoutedEventArgs e)
    {
        var current = IconList.SelectedItems.Cast<IconRow>().ToHashSet();
        IconList.SelectAll();
        foreach (var row in current)
        {
            IconList.SelectedItems.Remove(row);
        }
    }

    private void SelectGroup_Click(object sender, RoutedEventArgs e)
    {
        string? groupId = CurrentGroupId();
        IconList.SelectedItems.Clear();
        foreach (var row in Rows)
        {
            bool include = groupId == null
                ? CurrentFilterIncludes(row)
                : AppServices.Groups.GroupOf(NameNormalizer.Normalize(row.Name)) == groupId;
            if (include)
            {
                IconList.SelectedItems.Add(row);
            }
        }

        UpdateStatus();
    }

    private bool CurrentFilterIncludes(IconRow row)
    {
        var selected = GroupCombo.SelectedItem as GroupFilter;
        if (selected == null || selected.Id == AllFilterId)
        {
            return true;
        }

        if (selected.Id == UngroupedFilterId)
        {
            return row.GroupName.Length == 0;
        }

        return row.GroupName == selected.Label;
    }

    private void IconList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateStatus();

    private void UpdateStatus()
    {
        StatusText.Text = $"共 {_allRows.Count} 个图标 · 显示 {Rows.Count} 个 · 隐藏 {_allRows.Count(r => r.IsHidden)} 个 · 选中 {IconList.SelectedItems.Count} 个";
    }

    private async void Hide_Click(object sender, RoutedEventArgs e)
    {
        var selected = IconList.SelectedItems.Cast<IconRow>().ToList();
        if (selected.Count == 0)
        {
            ShowStatus("请先选择要隐藏的图标", true);
            return;
        }

        var answer = MessageBox.Show($"将隐藏选中的 {selected.Count} 个图标（修改文件隐藏属性，可在本页恢复）。\n\n隐藏前会自动保存位置，显示时还原。",
            "确认隐藏", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK)
        {
            return;
        }

        var result = AppServices.Visibility.Hide(selected.Select(r => r.FullPath).ToList());
        AppServices.History.Append($"图标管理：隐藏 {result.Success} 个" + (result.Failed.Count > 0 ? $"，失败 {result.Failed.Count}（{string.Join("；", result.Failed.Take(3))}）" : ""));
        ShowStatus($"已隐藏 {result.Success} 个图标" + (result.Failed.Count > 0 ? $"，失败 {result.Failed.Count} 个" : "") + "。若布局编辑页已打开，请重新载入以同步显示。");
        RefreshAll();
    }

    private void Show_Click(object sender, RoutedEventArgs e)
    {
        var selected = IconList.SelectedItems.Cast<IconRow>().ToList();
        if (selected.Count == 0)
        {
            ShowStatus("请先选择要显示的图标", true);
            return;
        }

        var result = AppServices.Visibility.Show(selected.Select(r => r.FullPath).ToList());
        AppServices.History.Append($"图标管理：显示 {result.Success} 个" + (result.Failed.Count > 0 ? $"，失败 {result.Failed.Count}（{string.Join("；", result.Failed.Take(3))}）" : ""));
        ShowStatus($"已显示 {result.Success} 个图标（位置已还原）" + (result.Failed.Count > 0 ? $"，失败 {result.Failed.Count} 个" : "") + "。若布局编辑页已打开，请重新载入以同步显示。");
        RefreshAll();
    }

    private async void CreateGroup_Click(object sender, RoutedEventArgs e)
    {
        string? name = PromptInput("新建分组", "分组名称，如：工作");
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        try
        {
            AppServices.Groups.Create(name);
            ShowStatus($"已创建分组“{name.Trim()}”");
            RefreshGroupCombo();
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message, true);
        }
    }

    private async void RenameGroup_Click(object sender, RoutedEventArgs e)
    {
        string? groupId = CurrentGroupId();
        if (groupId == null)
        {
            ShowStatus("请先在分组下拉框选择要重命名的分组", true);
            return;
        }

        string? name = PromptInput("重命名分组", "新名称", AppServices.Groups.GroupName(groupId) ?? "");
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        try
        {
            AppServices.Groups.Rename(groupId, name);
            ShowStatus($"已重命名分组为“{name.Trim()}”");
            RefreshGroupCombo();
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message, true);
        }
    }

    private void DeleteGroup_Click(object sender, RoutedEventArgs e)
    {
        string? groupId = CurrentGroupId();
        if (groupId == null)
        {
            ShowStatus("请先在分组下拉框选择要删除的分组", true);
            return;
        }

        var answer = MessageBox.Show($"确定删除分组“{AppServices.Groups.GroupName(groupId)}”吗？组内图标不会被删除，仅移出分组。",
            "确认删除分组", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.OK)
        {
            return;
        }

        AppServices.Groups.Delete(groupId);
        ShowStatus("已删除分组");
        RefreshGroupCombo();
    }

    private void AssignToGroup_Click(object sender, RoutedEventArgs e)
    {
        string? groupId = CurrentGroupId();
        if (groupId == null)
        {
            ShowStatus("请先在分组下拉框选择目标分组（“全部/未分组”不是分组）", true);
            return;
        }

        var selected = IconList.SelectedItems.Cast<IconRow>().ToList();
        if (selected.Count == 0)
        {
            ShowStatus("请先选择要分配的图标", true);
            return;
        }

        foreach (var row in selected)
        {
            AppServices.Groups.Assign(NameNormalizer.Normalize(row.Name), groupId);
        }

        ShowStatus($"已把 {selected.Count} 个图标移入分组“{AppServices.Groups.GroupName(groupId)}”");
        RefreshAll();
    }

    private void UnassignGroup_Click(object sender, RoutedEventArgs e)
    {
        var selected = IconList.SelectedItems.Cast<IconRow>().ToList();
        if (selected.Count == 0)
        {
            ShowStatus("请先选择要移出分组的图标", true);
            return;
        }

        foreach (var row in selected)
        {
            AppServices.Groups.Assign(NameNormalizer.Normalize(row.Name), null);
        }

        ShowStatus($"已把 {selected.Count} 个图标移出分组");
        RefreshAll();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshAll();

    private void GroupCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateStatus();

    /// <summary>简单输入对话框（WPF 无内置）。</summary>
    private static string? PromptInput(string title, string prompt, string initial = "")
    {
        var window = new Window
        {
            Title = title,
            Width = 360,
            Height = 160,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ResizeMode = ResizeMode.NoResize,
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Children =
                {
                    new TextBlock { Text = prompt, Margin = new Thickness(0, 0, 0, 8) },
                    new TextBox { Text = initial, Height = 26 }
                }
            }
        };
        string? result = null;
        var box = (TextBox)((StackPanel)window.Content).Children[1];
        var ok = new Button { Content = "确定", Width = 80, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        ok.Click += (_, _) => { result = box.Text; window.DialogResult = true; };
        ((StackPanel)window.Content).Children.Add(ok);
        window.ShowDialog();
        return result;
    }

    private void ShowStatus(string text, bool isError = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = new SolidColorBrush(
            isError ? Color.FromRgb(200, 60, 60) : Color.FromRgb(16, 124, 16));
    }
}
