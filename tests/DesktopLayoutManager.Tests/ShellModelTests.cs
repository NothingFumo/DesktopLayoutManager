using DesktopLayoutManager.Core.Cli;
using DesktopLayoutManager.Core.Shell;

namespace DesktopLayoutManager.Tests;

/// <summary>托盘菜单结构 + 启动顺序判定。</summary>
public class ShellModelTests
{
    [Fact]
    public void 托盘菜单_结构与勾选态()
    {
        var menu = TrayMenuModel.Build(guardRunning: true, autoStartEnabled: false,
            undoAvailable: true, groups: ["工作", "游戏"]);

        Assert.Equal(15, menu.Count); // 9 个命令 + 4 条分隔线 + 1 组隐藏 + 1 退出

        Assert.Equal(TrayCommand.OpenMainWindow, menu[0].Command);
        Assert.True(menu.First(m => m.Text == "撤销上次恢复").Checked);
        Assert.False(menu.First(m => m.Text == "开机自启").Checked);
        Assert.True(menu.First(m => m.Text == "自动守护").Checked);
        Assert.Equal(TrayCommand.Exit, menu[^1].Command);
    }

    [Fact]
    public void 托盘菜单_切换模式子项与分组子项()
    {
        var menu = TrayMenuModel.Build(false, false, false, ["工作"]);
        var switchMode = menu.First(m => m.Text == "切换显示模式");
        Assert.Equal(4, switchMode.Children.Count);
        Assert.Equal(TrayCommand.SwitchExternal, switchMode.Children[^1].Command);

        var groupHide = menu.First(m => m.Text == "按组隐藏图标");
        Assert.Equal(2, groupHide.Children.Count); // 全部 + 工作
        Assert.Equal("全部", groupHide.Children[0].Text);
    }

    [Fact]
    public void 启动顺序_命令行优先于托盘与单实例()
    {
        Assert.Equal(StartupPlan.CommandLine, StartupFlow.Decide(["--tray"], hasCommandLineWork: true));
        Assert.Equal(StartupPlan.GuiTrayOnly, StartupFlow.Decide(["--tray"], false));
        Assert.Equal(StartupPlan.Gui, StartupFlow.Decide([], false));
    }

    [Fact]
    public void 命令行判定_需要完整参数()
    {
        Assert.True(CliRunner.Supports(["--capture", "a.json"]));
        Assert.True(CliRunner.Supports(["--restore", "a.json"]));
        Assert.True(CliRunner.Supports(["--clean-display-cache"]));
        Assert.False(CliRunner.Supports(["--capture"])); // 缺路径
        Assert.False(CliRunner.Supports([]));
    }
}
