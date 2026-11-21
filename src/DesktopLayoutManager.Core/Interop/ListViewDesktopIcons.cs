namespace DesktopLayoutManager.Core.Interop;

/// <summary>
///     <see cref="IDesktopIcons" /> 的 SysListView32 adapter：跨进程消息读写桌面图标位置。
///     Token = <c>lv:{索引}</c>；索引仅在当次枚举内有效，调用方必须在同一次读取后立刻使用。
/// </summary>
public sealed class ListViewDesktopIcons : IDesktopIcons
{
    private const string TokenPrefix = "lv:";
    private readonly DesktopListView _listView;

    public ListViewDesktopIcons(DesktopListView? listView = null)
    {
        _listView = listView ?? new DesktopListView();
    }

    public IReadOnlyList<DesktopIconHandle> ReadIcons()
    {
        return _listView.ReadIcons()
            .Select(i => new DesktopIconHandle(TokenPrefix + i.Index, i.Name, i.X, i.Y))
            .ToList();
    }

    public int SetPositions(IReadOnlyList<(string Token, int X, int Y)> targets)
    {
        var applied = 0;
        foreach (var (token, x, y) in targets)
            if (token.StartsWith(TokenPrefix, StringComparison.Ordinal)
                && int.TryParse(token.Substring(TokenPrefix.Length), out var index))
            {
                _listView.SetPosition(index, x, y);
                applied++;
            }

        return applied;
    }
}
