using System.Runtime.InteropServices;
using System.Text;

namespace DesktopLayoutManager.Core.Interop;

/// <summary>桌面图标（PIDL 身份 + 位置 + 显示名）。</summary>
public sealed record ShellIcon(string PidlBase64, int X, int Y, string Name);

/// <summary>
/// 桌面文件夹视图（IFolderView COM）：以 PIDL 为图标身份读写位置。
/// 比 ListView 名称/索引方案更稳定：PIDL 对改名、显示名变化、扩展名显示设置免疫。
/// 参考：DesktopIconLayout 项目验证过的 Shell 接口链。
/// </summary>
public sealed class ShellFolderView
{
    public const int CsvIdlDesktop = 0;
    public const int SwcDesktop = 0x8;
    public const int SwfoNeedDispatch = 0x1;
    public const uint SvgioAllView = 0x2;
    public const uint SvsiPositionItem = 0x80;
    private const uint SigdnNormalDisplay = 0;

    private static readonly Guid ClsidShellWindows = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
    private static readonly Guid SidSTopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    private static readonly Guid IidIShellBrowser = new("000214E2-0000-0000-C000-000000000046");
    private static readonly Guid IidIFolderView = new("CDE725B0-CCC9-4519-917E-325D72FAB4CE");

    [DllImport("shell32.dll")]
    private static extern uint ILGetSize(IntPtr pidl);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetNameFromIDList(IntPtr pidl, uint sigdn, out IntPtr ppszName);

    [DllImport("ole32.dll")]
    private static extern void CoTaskMemFree(IntPtr pv);

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct POINT
    {
        public readonly int X;
        public readonly int Y;

        public POINT(int x, int y)
        {
            X = x;
            Y = y;
        }
    }

    [ComImport]
    [Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IComServiceProvider
    {
        [PreserveSig]
        int QueryService(ref Guid guidService, ref Guid riid, out IntPtr ppvObject);
    }

    [ComImport]
    [Guid("000214E2-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        [PreserveSig] int GetWindow(out IntPtr windowHandle);
        [PreserveSig] int ContextSensitiveHelp([MarshalAs(UnmanagedType.Bool)] bool enterMode);
        [PreserveSig] int InsertMenusSB(IntPtr sharedMenu, IntPtr menuWidths);
        [PreserveSig] int SetMenuSB(IntPtr sharedMenu, IntPtr reserved, IntPtr activeObject);
        [PreserveSig] int RemoveMenusSB(IntPtr sharedMenu);
        [PreserveSig] int SetStatusTextSB([MarshalAs(UnmanagedType.LPWStr)] string statusText);
        [PreserveSig] int EnableModelessSB([MarshalAs(UnmanagedType.Bool)] bool enable);
        [PreserveSig] int TranslateAcceleratorSB(IntPtr message, ushort commandId);
        [PreserveSig] int BrowseObject(IntPtr pidl, uint flags);
        [PreserveSig] int GetViewStateStream(uint mode, out IntPtr stream);
        [PreserveSig] int GetControlWindow(uint controlId, out IntPtr windowHandle);
        [PreserveSig] int SendControlMsg(uint controlId, uint message, IntPtr wParam, IntPtr lParam, out IntPtr result);
        [PreserveSig] int QueryActiveShellView(out IntPtr shellView);
        [PreserveSig] int OnViewWindowActive(IntPtr shellView);
        [PreserveSig] int SetToolbarItems(IntPtr buttons, uint buttonCount, uint flags);
    }

    [ComImport]
    [Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFolderView
    {
        [PreserveSig] int GetCurrentViewMode(out uint viewMode);
        [PreserveSig] int SetCurrentViewMode(uint viewMode);
        [PreserveSig] int GetFolder(ref Guid riid, out IntPtr folder);
        [PreserveSig] int Item(int itemIndex, out IntPtr pidl);
        [PreserveSig] int ItemCount(uint flags, out int itemCount);
        [PreserveSig] int Items(uint flags, ref Guid riid, out IntPtr items);
        [PreserveSig] int GetSelectionMarkedItem(out int itemIndex);
        [PreserveSig] int GetFocusedItem(out int itemIndex);
        [PreserveSig] int GetItemPosition(IntPtr pidl, out POINT point);
        [PreserveSig] int GetSpacing(out POINT spacing);
        [PreserveSig] int GetDefaultSpacing(out POINT spacing);
        [PreserveSig] int GetAutoArrange();
        [PreserveSig] int SelectItem(int itemIndex, uint flags);
        [PreserveSig]
        int SelectAndPositionItems(
            uint itemCount,
            [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IntPtr[] pidls,
            [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] POINT[] points,
            uint flags);
    }

    /// <summary>读取桌面全部图标（PIDL + 位置 + 显示名）。</summary>
    public IReadOnlyList<ShellIcon> ReadIcons()
    {
        var view = FindFolderView();
        if (view == null)
        {
            throw new InvalidOperationException("无法连接桌面文件夹视图。");
        }

        int count;
        if (view.ItemCount(SvgioAllView, out count) < 0 || count <= 0 || count > 10000)
        {
            return [];
        }

        var result = new List<ShellIcon>(count);
        for (int i = 0; i < count; i++)
        {
            IntPtr pidl = IntPtr.Zero;
            try
            {
                if (view.Item(i, out pidl) < 0 || pidl == IntPtr.Zero)
                {
                    continue;
                }

                POINT point;
                if (view.GetItemPosition(pidl, out point) < 0)
                {
                    continue;
                }

                uint size = ILGetSize(pidl);
                if (size < 2 || size > 1024 * 1024)
                {
                    continue;
                }

                var bytes = new byte[size];
                Marshal.Copy(pidl, bytes, 0, (int)size);
                result.Add(new ShellIcon(
                    Convert.ToBase64String(bytes),
                    point.X,
                    point.Y,
                    GetDisplayName(pidl)));
            }
            finally
            {
                if (pidl != IntPtr.Zero)
                {
                    Marshal.FreeCoTaskMem(pidl);
                }
            }
        }

        return result;
    }

    /// <summary>按 PIDL 批量设置位置（应用布局，0 编辑时目标=当前 → 幂等）。</summary>
    public int SetPositions(IReadOnlyList<(string PidlBase64, int X, int Y)> targets)
    {
        if (targets.Count == 0)
        {
            return 0;
        }

        var view = FindFolderView();
        if (view == null)
        {
            throw new InvalidOperationException("无法连接桌面文件夹视图。");
        }

        int applied = 0;
        foreach (var (pidlBase64, x, y) in targets)
        {
            byte[] bytes;
            try
            {
                bytes = Convert.FromBase64String(pidlBase64);
            }
            catch (FormatException)
            {
                continue;
            }

            if (bytes.Length < 2 || bytes.Length > 1024 * 1024)
            {
                continue;
            }

            IntPtr pidl = Marshal.AllocCoTaskMem(bytes.Length);
            try
            {
                Marshal.Copy(bytes, 0, pidl, bytes.Length);
                var pidls = new[] { pidl };
                var points = new[] { new POINT(x, y) };
                if (view.SelectAndPositionItems(1, pidls, points, SvsiPositionItem) >= 0)
                {
                    applied++;
                }
            }
            finally
            {
                Marshal.FreeCoTaskMem(pidl);
            }
        }

        return applied;
    }

    /// <summary>获取桌面 IFolderView 接口（异常上抛给调用方记录具体步骤）。</summary>
    private static IFolderView? FindFolderView()
    {
        IntPtr browserPtr = IntPtr.Zero;
        IntPtr viewPtr = IntPtr.Zero;
        IntPtr folderViewPtr = IntPtr.Zero;
        try
        {
            var shellWindowsType = Type.GetTypeFromCLSID(ClsidShellWindows, throwOnError: true)
                ?? throw new InvalidOperationException("无法创建 Shell Windows 对象。");
            dynamic shellWindows = Activator.CreateInstance(shellWindowsType)
                ?? throw new InvalidOperationException("无法创建 Shell Windows 对象。");

            object location = CsvIdlDesktop;
            object root = null!;
            int windowHandle;
            object dispatch = shellWindows.FindWindowSW(
                ref location, ref root, SwcDesktop, out windowHandle, SwfoNeedDispatch)
                ?? throw new InvalidOperationException("无法连接当前桌面窗口。");
            if (dispatch is not IComServiceProvider serviceProvider)
            {
                throw new InvalidOperationException("桌面窗口不支持服务接口。");
            }

            var service = SidSTopLevelBrowser;
            var browserId = IidIShellBrowser;
            if (serviceProvider.QueryService(ref service, ref browserId, out browserPtr) < 0
                || browserPtr == IntPtr.Zero)
            {
                throw new InvalidOperationException("无法取得桌面浏览器。");
            }

            var browser = (IShellBrowser)Marshal.GetObjectForIUnknown(browserPtr);
            if (browser.QueryActiveShellView(out viewPtr) < 0 || viewPtr == IntPtr.Zero)
            {
                throw new InvalidOperationException("无法取得当前桌面视图。");
            }

            var viewId = IidIFolderView;
            if (Marshal.QueryInterface(viewPtr, ref viewId, out folderViewPtr) < 0
                || folderViewPtr == IntPtr.Zero)
            {
                throw new InvalidOperationException("当前桌面不支持图标位置接口。");
            }

            return (IFolderView)Marshal.GetObjectForIUnknown(folderViewPtr);
        }
        finally
        {
            if (folderViewPtr != IntPtr.Zero)
            {
                Marshal.Release(folderViewPtr);
            }

            if (viewPtr != IntPtr.Zero)
            {
                Marshal.Release(viewPtr);
            }

            if (browserPtr != IntPtr.Zero)
            {
                Marshal.Release(browserPtr);
            }
        }
    }

    /// <summary>PIDL → 显示名（SIGDN_NORMALDISPLAY，与桌面 ListView 显示名一致）。</summary>
    private static string GetDisplayName(IntPtr pidl)
    {
        if (SHGetNameFromIDList(pidl, SigdnNormalDisplay, out IntPtr namePtr) == 0 && namePtr != IntPtr.Zero)
        {
            try
            {
                return Marshal.PtrToStringUni(namePtr) ?? string.Empty;
            }
            finally
            {
                CoTaskMemFree(namePtr);
            }
        }

        return string.Empty;
    }
}
