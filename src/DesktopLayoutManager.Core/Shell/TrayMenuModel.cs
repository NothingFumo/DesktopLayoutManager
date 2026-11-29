namespace DesktopLayoutManager.Core.Shell;

/// <summary>托盘菜单命令（与显示文本解耦，便于测试与两壳共用）。</summary>
public enum TrayCommand
{
    OpenMainWindow,
    Capture,
    RestoreLatest,
    UndoRestore,
    SwitchExtend,
    SwitchInternal,
    SwitchClone,
    SwitchExternal,
    HideAll,
    ShowAll,
    GroupHide,
    ToggleGuard,
    ToggleAutoStart,
    Exit
}

/// <summary>托盘菜单项：文本 + 命令 + 勾选态 + 子项；分隔线用 IsSeparator。</summary>
public sealed record TrayMenuItem(
    string Text,
    TrayCommand? Command = null,
    bool Checked = false,
    bool IsSeparator = false)
{
    public IReadOnlyList<TrayMenuItem> Children { get; init; } = [];
}

/// <summary>
///     托盘菜单模型：结构、顺序、勾选态只在这里定义。
///     两个壳只做「模型 → 原生 MenuItem」的映射，不再各写一份菜单。
/// </summary>
public static class TrayMenuModel
{
    public static IReadOnlyList<TrayMenuItem> Build(
        bool guardRunning,
        bool autoStartEnabled,
        bool undoAvailable,
        IReadOnlyList<string> groups)
    {
        var groupChildren = new List<TrayMenuItem> { new("全部", TrayCommand.GroupHide) };
        groupChildren.AddRange(groups.Select(g => new TrayMenuItem(g, TrayCommand.GroupHide)));

        var switchMode = new TrayMenuItem("切换显示模式")
        {
            Children =
            [
                new TrayMenuItem("扩展 extend", TrayCommand.SwitchExtend),
                new TrayMenuItem("仅电脑屏幕 internal", TrayCommand.SwitchInternal),
                new TrayMenuItem("复制 clone", TrayCommand.SwitchClone),
                new TrayMenuItem("仅第二屏幕 external", TrayCommand.SwitchExternal)
            ]
        };

        return
        [
            new TrayMenuItem("打开主界面", TrayCommand.OpenMainWindow),
            new TrayMenuItem("", IsSeparator: true),
            new TrayMenuItem("采集并保存布局", TrayCommand.Capture),
            new TrayMenuItem("立即恢复上次布局", TrayCommand.RestoreLatest),
            new TrayMenuItem("撤销上次恢复", TrayCommand.UndoRestore, undoAvailable),
            switchMode,
            new TrayMenuItem("", IsSeparator: true),
            new TrayMenuItem("隐藏全部图标", TrayCommand.HideAll),
            new TrayMenuItem("显示全部图标", TrayCommand.ShowAll),
            new TrayMenuItem("按组隐藏图标", TrayCommand.GroupHide) { Children = groupChildren },
            new TrayMenuItem("", IsSeparator: true),
            new TrayMenuItem("自动守护", TrayCommand.ToggleGuard, guardRunning),
            new TrayMenuItem("开机自启", TrayCommand.ToggleAutoStart, autoStartEnabled),
            new TrayMenuItem("", IsSeparator: true),
            new TrayMenuItem("退出", TrayCommand.Exit)
        ];
    }
}
