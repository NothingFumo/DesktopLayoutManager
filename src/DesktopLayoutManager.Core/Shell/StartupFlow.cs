namespace DesktopLayoutManager.Core.Shell;

public enum StartupPlan
{
    CommandLine,
    Gui,
    GuiTrayOnly
}

/// <summary>
///     启动决策：命令行优先于单实例（ADR-0002），--tray 表示只进托盘。
///     纯函数；两个壳只按结果执行，不再各自维护同一套顺序。
/// </summary>
public static class StartupFlow
{
    public static StartupPlan Decide(string[] args, bool hasCommandLineWork)
    {
        if (hasCommandLineWork) return StartupPlan.CommandLine;
        return args.Contains("--tray", StringComparer.OrdinalIgnoreCase)
            ? StartupPlan.GuiTrayOnly
            : StartupPlan.Gui;
    }
}
