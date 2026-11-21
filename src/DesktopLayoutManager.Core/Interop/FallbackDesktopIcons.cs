namespace DesktopLayoutManager.Core.Interop;

/// <summary>
///     <see cref="IDesktopIcons" /> 的回退 adapter：读写都先试 primary（PIDL），
///     抛异常时落到 secondary（ListView）。Explorer 重建视图期间 PIDL 链可能失败。
/// </summary>
public sealed class FallbackDesktopIcons : IDesktopIcons
{
    private readonly IDesktopIcons _primary;
    private readonly IDesktopIcons _secondary;

    public FallbackDesktopIcons(IDesktopIcons primary, IDesktopIcons secondary)
    {
        _primary = primary;
        _secondary = secondary;
    }

    public IReadOnlyList<DesktopIconHandle> ReadIcons()
    {
        try
        {
            return _primary.ReadIcons();
        }
        catch
        {
            return _secondary.ReadIcons();
        }
    }

    public int SetPositions(IReadOnlyList<(string Token, int X, int Y)> targets)
    {
        try
        {
            return _primary.SetPositions(targets);
        }
        catch
        {
            return _secondary.SetPositions(targets);
        }
    }
}
