namespace DesktopLayoutManager.Core.Presentation;

/// <summary>守护状态的两个文案（概览、托盘气泡共用），避免两壳各写一套判断。</summary>
public static class GuardStatusPresenter
{
    public static string StatusText(bool running)
    {
        return running ? "守护状态：运行中" : "守护状态：已停止";
    }

    public static string ToggleButtonText(bool running)
    {
        return running ? "停止守护" : "启动守护";
    }
}
