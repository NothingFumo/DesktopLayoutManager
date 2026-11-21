namespace DesktopLayoutManager.Core.Interop;

/// <summary>
///     <see cref="IDesktopIcons" /> 的 PIDL adapter：走 IFolderView（ShellFolderView）。
///     Token = PIDL Base64，对改名/显示名变化/扩展名设置免疫。
/// </summary>
public sealed class PidlDesktopIcons : IDesktopIcons
{
    private readonly ShellFolderView _view;

    public PidlDesktopIcons(ShellFolderView? view = null)
    {
        _view = view ?? new ShellFolderView();
    }

    public IReadOnlyList<DesktopIconHandle> ReadIcons()
    {
        return _view.ReadIcons()
            .Select(i => new DesktopIconHandle(i.PidlBase64, i.Name, i.X, i.Y))
            .ToList();
    }

    public int SetPositions(IReadOnlyList<(string Token, int X, int Y)> targets)
    {
        return _view.SetPositions(targets);
    }
}
