using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DesktopLayoutManager.App.Interop;

/// <summary>
/// Win32 托盘图标（Shell_NotifyIcon），不依赖 WinForms。
/// 托盘窗口运行在独立 STA 线程：窗口过程与 TrackPopupMenu 模态循环与 WinUI 输入系统完全隔离
/// （WinUI 3 UI 线程窗口过程内直接弹出菜单会死锁/崩溃）；菜单点击回调转发回 UI 线程。
/// </summary>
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
    private const uint WmClose = 0x0010;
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

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool InsertMenuW(IntPtr hMenu, uint uPosition, uint uFlags, IntPtr uIdNewItem, string? lpNewItem);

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

    [DllImport("user32.dll")]
    private static extern bool GetMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessageW(ref MSG lpMsg);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int nExitCode);

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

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
    private readonly Microsoft.UI.Dispatching.DispatcherQueue _uiDispatcher;
    private readonly Thread _trayThread;
    private readonly ManualResetEvent _ready = new(false);
    private IntPtr _hWnd;
    private NotifyIconData _nid;
    private IntPtr _hIcon;
    private bool _disposed;

    /// <summary>托盘菜单项点击回调：(id, checked?)（在 UI 线程触发）。</summary>
    public Action<int, bool?>? MenuClicked;

    /// <summary>右键时提供菜单项（在托盘线程调用，需线程安全）。</summary>
    public Func<IReadOnlyList<MenuItem>>? MenuProvider;

    public NativeTrayIcon()
    {
        // UI 线程的 DispatcherQueue：菜单点击回调转发回 UI 线程
        _uiDispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        _wndProc = WndProcHandler;
        _trayThread = new Thread(TrayThreadMain)
        {
            IsBackground = true,
            Name = "DesktopLayoutManagerTray"
        };
        _trayThread.SetApartmentState(ApartmentState.STA);
        _trayThread.Start();
        _ready.WaitOne(5000); // 等待托盘窗口创建完成
    }

    /// <summary>托盘线程入口：注册类 → 创建窗口 → 托盘图标 → 消息循环。</summary>
    private void TrayThreadMain()
    {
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

        _ready.Set();

        // 消息循环（独立线程，与 WinUI 输入完全隔离）
        while (GetMessageW(out var msg, IntPtr.Zero, 0, 0))
        {
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }
    }

    public void SetTooltip(string text)
    {
        _nid.szTip = text;
        Shell_NotifyIconW(NimModify, ref _nid);
    }

    /// <summary>显示气泡通知（任意线程可调用）。</summary>
    public void ShowBalloon(string title, string text, bool isError = false)
    {
        _nid.uFlags |= 0x00000010; // NIF_INFO
        _nid.szInfoTitle = title;
        _nid.szInfo = text;
        _nid.dwInfoFlags = (uint)(isError ? 0x00000003 : 0x00000001); // NIIF_ERROR : NIIF_INFO
        Shell_NotifyIconW(NimModify, ref _nid);
        _nid.uFlags &= 0xFFFFFFEFu; // 清 NIF_INFO
    }

    /// <summary>弹出上下文菜单（托盘线程内调用：模态循环与 WinUI 隔离，不会死锁）。</summary>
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
                // 回调转发回 UI 线程（App 侧可安全操作窗口/页面）
                var clicked = MenuClicked;
                var isChecked = item?.IsChecked;
                _uiDispatcher.TryEnqueue(() => clicked?.Invoke((int)cmd, isChecked));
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
                InsertMenuW(menu, 0xFFFFFFFFu, MfSeparator, IntPtr.Zero, null);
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
                // MF_POPUP：uIdNewItem = 子菜单句柄（UINT_PTR，64 位不可截断）
                InsertMenuW(menu, 0xFFFFFFFFu, flags | MfPopup, sub, item.Text);
                item.Id = id++;
            }
            else
            {
                InsertMenuW(menu, 0xFFFFFFFFu, flags, new IntPtr(id), item.Text);
                item.Id = id++;
            }
        }
    }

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
                    // 托盘线程内直接弹出（模态循环在本线程，与 WinUI 输入隔离）
                    ShowMenu(MenuProvider());
                }
            }
            else if (l == WmLButtonUp)
            {
                var clicked = MenuClicked;
                _uiDispatcher.TryEnqueue(() => clicked?.Invoke(0, null)); // 主动作
            }
        }
        else if (msg == WmClose)
        {
            DestroyWindow(hWnd);
            PostQuitMessage(0);
            return IntPtr.Zero;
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
        try
        {
            Shell_NotifyIconW(NimDelete, ref _nid);
            if (_hIcon != IntPtr.Zero)
            {
                DestroyIcon(_hIcon);
                _hIcon = IntPtr.Zero;
            }

            if (_hWnd != IntPtr.Zero)
            {
                PostMessageW(_hWnd, WmClose, IntPtr.Zero, IntPtr.Zero); // 退出托盘线程消息循环
                _trayThread.Join(2000);
            }
        }
        catch
        {
            // 清理失败不阻塞进程退出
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
