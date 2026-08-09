using System.Runtime.InteropServices;
using DesktopLayoutManager.Core.Interop;
using DesktopLayoutManager.Core.Model;
using DesktopLayoutManager.Core.Registry;

namespace DesktopLayoutManager.Core.Services;

/// <summary>
/// 采集服务：读取当前桌面图标位置与屏幕状态，生成 Snapshot。
/// </summary>
public sealed class LayoutCaptureService
{
    private readonly DesktopListView _listView;
    private readonly ShellBagStore _shellBag;

    public LayoutCaptureService(DesktopListView listView, ShellBagStore shellBag)
    {
        _listView = listView;
        _shellBag = shellBag;
    }

    /// <summary>采集当前桌面现场。</summary>
    public Snapshot Capture(string name, bool includeIconLayouts = true)
    {
        var icons = _listView.ReadIcons();
        var screens = ScreenProbe.ReadScreens();
        var topology = BuildTopology(screens);

        var layout = new Layout
        {
            Grid = InferGrid(icons),
            Icons = icons.Select(i => new IconEntry(
                i.Name,
                i.X,
                i.Y,
                GridCellOf(i.X, icons.Select(x => x.X).Distinct().OrderBy(v => v).ToList()),
                GridCellOf(i.Y, icons.Select(x => x.Y).Distinct().OrderBy(v => v).ToList()),
                IconKind.Item)).ToList()
        };

        return new Snapshot
        {
            Name = name,
            Layout = layout,
            Screens = screens,
            Topology = topology,
            ViewState = _shellBag.ReadViewState(),
            IconLayoutsBytes = includeIconLayouts ? _shellBag.ReadIconLayouts() : null
        };
    }

    /// <summary>根据当前屏幕构建拓扑签名。</summary>
    public static TopologySignature BuildTopology(IReadOnlyList<ScreenState> screens)
    {
        var ordered = screens.OrderBy(s => s.DeviceName, StringComparer.OrdinalIgnoreCase).ToList();
        int primary = ordered.FindIndex(s => s.IsPrimary);
        return new TopologySignature
        {
            ScreenCount = screens.Count,
            Screens = ordered.Select(s => new ScreenBounds(s.DeviceName, s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height)).ToList(),
            PrimaryScreenIndex = primary,
            Dpi = primary >= 0 ? ScreenProbe.GetMonitorDpi(ordered[primary].DeviceName) : 0
        };
    }

    /// <summary>由像素位置推导网格：唯一列数 × 唯一行数。</summary>
    public static Grid InferGrid(IReadOnlyList<DesktopIcon> icons)
    {
        if (icons.Count == 0)
        {
            return new Grid(0, 0);
        }

        int cols = icons.Select(i => i.X).Distinct().Count();
        int rows = icons.Select(i => i.Y).Distinct().Count();
        return new Grid(Math.Max(cols, 1), Math.Max(rows, 1));
    }

    private static int GridCellOf(int value, IReadOnlyList<int> sortedDistinct)
    {
        for (int i = 0; i < sortedDistinct.Count; i++)
        {
            if (sortedDistinct[i] == value)
            {
                return i;
            }
        }

        return 0;
    }
}

/// <summary>屏幕枚举与 DPI 探测（P/Invoke，避免 WinForms 依赖）。</summary>
public static class ScreenProbe
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public NativeRect rcMonitor;
        public NativeRect rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
        public Rect ToRect() => new(Left, Top, Right - Left, Bottom - Top);
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr lprcMonitor, IntPtr dwData);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hMonitor, int dpiType, out uint dpiX, out uint dpiY);

    public static IReadOnlyList<ScreenState> ReadScreens()
    {
        var result = new List<ScreenState>();
        var monitorDpis = new Dictionary<IntPtr, uint>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMon, hdc, rect, data) =>
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfoW(hMon, ref info))
            {
                if (GetDpiForMonitor(hMon, 0 /*MDT_EFFECTIVE_DPI*/, out uint dpiX, out _) == 0)
                {
                    monitorDpis[hMon] = dpiX;
                }

                result.Add(new ScreenState(
                    "DISPLAY" + (result.Count + 1),
                    (info.dwFlags & 1) != 0,
                    info.rcMonitor.ToRect(),
                    info.rcWork.ToRect(),
                    32));
            }

            return true;
        }, IntPtr.Zero);

        if (result.Count == 0)
        {
            throw new InvalidOperationException("无法枚举显示器。");
        }

        return result;
    }

    /// <summary>按设备名查 DPI（仅对枚举到的监视器有效，失败返回 0）。</summary>
    public static int GetMonitorDpi(string deviceName)
    {
        int dpi = 0;
        int index = 0;
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMon, hdc, rect, data) =>
        {
            if (index++ == MonitorIndex(deviceName))
            {
                if (GetDpiForMonitor(hMon, 0, out uint dpiX, out _) == 0)
                {
                    dpi = (int)dpiX;
                }
            }

            return true;
        }, IntPtr.Zero);
        return dpi;
    }

    private static int MonitorIndex(string deviceName)
    {
        // 设备名形如 \\.\DISPLAY1；提取序号
        var last = deviceName.AsSpan().LastIndexOfAny("123456789");
        return last >= 0 && int.TryParse(deviceName.AsSpan(last, deviceName.Length - last), out int n) ? n - 1 : 0;
    }
}
