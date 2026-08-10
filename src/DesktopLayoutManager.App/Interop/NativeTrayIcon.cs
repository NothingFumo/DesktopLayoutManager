using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DesktopLayoutManager.App.Interop;

/// <summary>Win32 托盘图标（Shell_NotifyIcon），不依赖 WinForms。</summary>
public sealed class NativeTrayIcon : IDisposable
{
    private const uint WmApp = 0x8000;
    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;
    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;
    private const uint WmUser = 0x0400;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmRButtonUp = 0x0205;
    private const uint WmCommand = 0x0111;
    private const uint TpmRightAlign = 0x0008;
    private const uint TpmBottomAlign = 0x0020;
    private const uint TpmNonotify = 0x0080;
    private const uint TpmReturncmd = 0x0100;
    private const uint MfString = 0x0000;
    private const uint MfPopup = 0x0010;
    private const uint MfSeparator = 0x0800;
    private const uint MfChecked = 0x0008;
    private const uint MfUnchecked = 0x0000;

    private const int IconBytes = 1024;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MenuItemInfo
    {
        public uint cbSize;
        public uint fMask;
        public uint fType;
        public uint fState;
        public uint wID;
        public IntPtr hSubMenu;
        public IntPtr hbmpChecked;
        public IntPtr hbmpUnchecked;
        public IntPtr dwItemData;
        public string dwTypeData;
        public uint cch;
        public IntPtr hbmpItem;
    }

    private delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NotifyIconData lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(uint dwExStyle, string lpClassName, string lpWindowName,
        uint dwStyle, int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassW(ref WndClass lpWndClass);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool InsertMenuW(IntPtr hMenu, uint uPosition, uint uFlags, uint uIdNewItem, string lpNewItem);

    [DllImport("user32.dll")]
    private static extern bool SetMenuDefaultItem(IntPtr hMenu, uint uItem, uint fByPos);

    [DllImport("user32.dll")]
    private static extern IntPtr TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point pt);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImageW(IntPtr hInstance, string lpImageName, uint type, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClass
    {
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string lpszMenuName;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string lpszClassName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    private const string ClassName = "DesktopLayoutManagerTrayWindow";
    private const uint MsgTrayCallback = WmUser + 1;

    private readonly WndProc _wndProc;
    private readonly IntPtr _hWnd;
    private NotifyIconData _nid;
    private IntPtr _hIcon;
    private bool _disposed;

    /// <summary>托盘菜单项点击回调：(id, checked?)</summary>
    public Action<int, bool?>? MenuClicked;

    /// <summary>右键时提供菜单项（在窗口过程上下文中同步弹出）。</summary>
    public Func<IReadOnlyList<MenuItem>>? MenuProvider;

    public NativeTrayIcon()
    {
        _wndProc = WndProcHandler;
        var hInstance = Process.GetCurrentProcess().Handle;
        var wc = new WndClass
        {
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = hInstance,
            lpszClassName = ClassName
        };
        RegisterClassW(ref wc);
        _hWnd = CreateWindowExW(0, ClassName, ClassName, 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);

        // 托盘图标：优先 Assets/app.ico（32px 帧），回退系统默认应用图标
        const uint ImageIcon = 0x2;
        const uint LrLoadFromFile = 0x0010;
        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        _hIcon = File.Exists(iconPath)
            ? LoadImageW(IntPtr.Zero, iconPath, ImageIcon, 32, 32, LrLoadFromFile)
            : LoadIconW(IntPtr.Zero, new IntPtr(32512)); // IDI_APPLICATION
        if (_hIcon == IntPtr.Zero)
        {
            _hIcon = LoadIconW(IntPtr.Zero, new IntPtr(32512));
        }
        _nid = new NotifyIconData
        {
            cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
            hWnd = _hWnd,
            uID = 1,
            uFlags = NifMessage | NifIcon | NifTip,
            uCallbackMessage = MsgTrayCallback,
            hIcon = _hIcon,
            szTip = "DesktopLayoutManager"
        };
        Shell_NotifyIconW(NimAdd, ref _nid);
    }

    public void SetTooltip(string text)
    {
        _nid.szTip = text;
        Shell_NotifyIconW(NimModify, ref _nid);
    }

    /// <summary>显示气泡通知。</summary>
    public void ShowBalloon(string title, string text, bool isError = false)
    {
        _nid.uFlags |= 0x00000010; // NIF_INFO
        _nid.szInfoTitle = title;
        _nid.szInfo = text;
        _nid.dwInfoFlags = (uint)(isError ? 0x00000003 : 0x00000001); // NIIF_ERROR : NIIF_INFO
        Shell_NotifyIconW(NimModify, ref _nid);
        _nid.uFlags &= 0xFFFFFFEFu; // 清 NIF_INFO
    }

    /// <summary>弹出上下文菜单（右键回调内调用）。</summary>
    public void ShowMenu(IReadOnlyList<MenuItem> items)
    {
        GetCursorPos(out var pt);
        var menu = CreatePopupMenu();
        try
        {
            BuildMenu(menu, items);
            SetMenuDefaultItem(menu, 0u, 1u);
            SetForegroundWindow(_hWnd);
            uint cmd = (uint)TrackPopupMenuEx(menu, TpmRightAlign | TpmBottomAlign | TpmNonotify | TpmReturncmd,
                pt.X, pt.Y, _hWnd, IntPtr.Zero);
            if (cmd != 0)
            {
                var item = FindItem(items, cmd);
                MenuClicked?.Invoke((int)cmd, item?.IsChecked);
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    private static void BuildMenu(IntPtr menu, IReadOnlyList<MenuItem> items)
    {
        uint id = 1;
        foreach (var item in items)
        {
            if (item.IsSeparator)
            {
                InsertMenuW(menu, 0xFFFFFFFFu, MfSeparator, 0u, null);
                continue;
            }

            uint flags = MfString;
            if (item.IsChecked == true)
            {
                flags |= MfChecked;
            }
            else if (item.IsChecked == false)
            {
                flags |= MfUnchecked;
            }

            if (item.Children.Count > 0)
            {
                var sub = CreatePopupMenu();
                BuildMenu(sub, item.Children);
                item.SubMenuHandle = sub;
                InsertMenuW(menu, 0xFFFFFFFFu, flags | MfPopup, id, item.Text);
                item.Id = id++;
                SetSubMenu(menu, item.Id, sub);
            }
            else
            {
                InsertMenuW(menu, 0xFFFFFFFFu, flags, id, item.Text);
                item.Id = id++;
            }
        }
    }

    [DllImport("user32.dll")]
    private static extern bool SetSubMenu(IntPtr hMenu, uint uItem, IntPtr hSubMenu);

    private static MenuItem? FindItem(IReadOnlyList<MenuItem> items, uint id)
    {
        foreach (var item in items)
        {
            if (item.Id == id)
            {
                return item;
            }

            if (item.Children.Count > 0 && FindItem(item.Children, id) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private IntPtr WndProcHandler(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == MsgTrayCallback)
        {
            uint l = (uint)lParam;
            if (l == WmRButtonUp)
            {
                if (MenuProvider != null)
                {
                    ShowMenu(MenuProvider());
                }
            }
            else if (l == WmLButtonUp)
            {
                MenuClicked?.Invoke(0, null); // 主动作
            }
        }

        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Shell_NotifyIconW(NimDelete, ref _nid);
        if (_hIcon != IntPtr.Zero)
        {
            DestroyIcon(_hIcon);
        }
    }
}

/// <summary>托盘菜单项。</summary>
public sealed class MenuItem
{
    public string Text { get; set; } = "";
    public bool IsSeparator { get; init; }
    public bool? IsChecked { get; set; }
    public List<MenuItem> Children { get; } = [];
    public uint Id { get; set; }
    public IntPtr SubMenuHandle { get; set; }
}
