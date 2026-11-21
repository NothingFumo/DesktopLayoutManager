namespace DesktopLayoutManager.Core.Interop;

/// <summary>桌面图标的句柄：Token 是 adapter 私有的身份（PIDL 或 ListView 索引），调用方只透传。</summary>
public sealed record DesktopIconHandle(string Token, string Name, int X, int Y);

/// <summary>
///     桌面图标读写的 seam：读取当前桌面全部图标，按句柄批量写像素位置（ListView 客户端坐标）。
///     生产有两个 adapter —— IFolderView/PIDL（身份稳定，默认）与 SysListView32（回退）；
///     测试用内存 adapter，布局恢复与编辑应用因此不再依赖真实桌面。
/// </summary>
public interface IDesktopIcons
{
    IReadOnlyList<DesktopIconHandle> ReadIcons();

    /// <summary>按句柄写位置，返回成功写入的图标数。</summary>
    int SetPositions(IReadOnlyList<(string Token, int X, int Y)> targets);
}

/// <summary>生产默认 adapter 组合：PIDL 优先，ListView 回退（Explorer 视图未就绪时仍可读写）。</summary>
public static class DesktopIcons
{
    public static IDesktopIcons CreateDefault()
    {
        return new FallbackDesktopIcons(new PidlDesktopIcons(), new ListViewDesktopIcons());
    }
}
