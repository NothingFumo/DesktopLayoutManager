using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using DesktopLayoutManager.Core.Model;

namespace DesktopLayoutManager.Core.Interop;

/// <summary>
/// 桌面 SysListView32 跨进程读写（文档验证过的恢复路径）。
/// 位置为 ListView 客户端像素坐标；按名称恢复比按索引恢复稳定。
/// </summary>
public sealed class DesktopListView
{
    private const uint LVM_FIRST = 0x1000;
    private const uint LVM_GETITEMCOUNT = LVM_FIRST + 4;
    private const uint LVM_SETITEMPOSITION = LVM_FIRST + 15;
    private const uint LVM_GETITEMPOSITION = LVM_FIRST + 16;
    private const uint LVM_GETITEMTEXTW = LVM_FIRST + 115;

    private const uint PROCESS_VM_OPERATION = 0x0008;
    private const uint PROCESS_VM_READ = 0x0010;
    private const uint PROCESS_VM_WRITE = 0x0020;
    private const uint PROCESS_QUERY_INFORMATION = 0x0400;
    private const uint MEM_COMMIT = 0x1000;
    private const uint MEM_RESERVE = 0x2000;
    private const uint MEM_RELEASE = 0x8000;
    private const uint PAGE_READWRITE = 0x04;
    private const uint LVIF_TEXT = 0x0001;

    private const int TextBufferBytes = 2048;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct LVITEM
    {
        public uint mask;
        public int iItem;
        public int iSubItem;
        public uint state;
        public uint stateMask;
        public IntPtr pszText;
        public int cchTextMax;
        public int iImage;
        public IntPtr lParam;
        public int iIndent;
        public int iGroupId;
        public uint cColumns;
        public IntPtr puColumns;
        public IntPtr piColFmt;
        public int iGroup;
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? cls, string? name);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? name);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAllocEx(IntPtr process, IntPtr address, UIntPtr size, uint allocationType, uint protect);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualFreeEx(IntPtr process, IntPtr address, UIntPtr size, uint freeType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteProcessMemory(IntPtr process, IntPtr address, byte[] buffer, int size, out IntPtr written);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, int size, out IntPtr read);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>查找桌面 ListView 句柄（Progman → SHELLDLL_DefView → SysListView32）。</summary>
    public IntPtr FindListView()
    {
        IntPtr defView = FindWindowEx(FindWindow("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView == IntPtr.Zero)
        {
            EnumWindows((hwnd, lParam) =>
            {
                IntPtr candidate = FindWindowEx(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (candidate != IntPtr.Zero)
                {
                    defView = candidate;
                    return false;
                }

                return true;
            }, IntPtr.Zero);
        }

        if (defView == IntPtr.Zero)
        {
            throw new InvalidOperationException("未找到桌面 SHELLDLL_DefView 窗口。");
        }

        IntPtr listView = FindWindowEx(defView, IntPtr.Zero, "SysListView32", "FolderView");
        if (listView == IntPtr.Zero)
        {
            listView = FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
        }

        if (listView == IntPtr.Zero)
        {
            throw new InvalidOperationException("未找到桌面 SysListView32 窗口。");
        }

        return listView;
    }

    /// <summary>读取全部图标：索引、名称、像素位置。</summary>
    public IReadOnlyList<DesktopIcon> ReadIcons()
    {
        IntPtr listView = FindListView();
        GetWindowThreadProcessId(listView, out uint pid);
        IntPtr process = OpenProcess(
            PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE | PROCESS_QUERY_INFORMATION,
            false,
            pid);
        if (process == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "无法打开 Explorer 进程。");
        }

        int itemSize = Marshal.SizeOf(typeof(LVITEM));
        int total = itemSize + TextBufferBytes + Marshal.SizeOf(typeof(POINT));
        IntPtr remote = VirtualAllocEx(process, IntPtr.Zero, (UIntPtr)total, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
        if (remote == IntPtr.Zero)
        {
            CloseHandle(process);
            throw new Win32Exception(Marshal.GetLastWin32Error(), "无法在 Explorer 中分配缓冲区。");
        }

        try
        {
            IntPtr remoteText = IntPtr.Add(remote, itemSize);
            IntPtr remotePoint = IntPtr.Add(remoteText, TextBufferBytes);
            int count = SendMessage(listView, LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero).ToInt32();
            if (count <= 0)
            {
                return [];
            }

            var icons = new List<DesktopIcon>(count);
            for (int i = 0; i < count; i++)
            {
                var item = new LVITEM
                {
                    mask = LVIF_TEXT,
                    iItem = i,
                    iSubItem = 0,
                    pszText = remoteText,
                    cchTextMax = TextBufferBytes / 2
                };

                var local = Marshal.AllocHGlobal(itemSize);
                try
                {
                    Marshal.StructureToPtr(item, local, false);
                    var itemBytes = new byte[itemSize];
                    Marshal.Copy(local, itemBytes, 0, itemSize);
                    WriteProcessMemory(process, remote, itemBytes, itemBytes.Length, out _);
                }
                finally
                {
                    Marshal.FreeHGlobal(local);
                }

                SendMessage(listView, LVM_GETITEMTEXTW, (IntPtr)i, remote);
                var textBuffer = new byte[TextBufferBytes];
                ReadProcessMemory(process, remoteText, textBuffer, textBuffer.Length, out _);
                string name = Encoding.Unicode.GetString(textBuffer).Split('\0')[0];

                SendMessage(listView, LVM_GETITEMPOSITION, (IntPtr)i, remotePoint);
                var pointBuffer = new byte[Marshal.SizeOf(typeof(POINT))];
                ReadProcessMemory(process, remotePoint, pointBuffer, pointBuffer.Length, out _);

                int x = BitConverter.ToInt32(pointBuffer, 0);
                int y = BitConverter.ToInt32(pointBuffer, 4);
                icons.Add(new DesktopIcon(i, name, x, y));
            }

            return icons;
        }
        finally
        {
            VirtualFreeEx(process, remote, UIntPtr.Zero, MEM_RELEASE);
            CloseHandle(process);
        }
    }

    /// <summary>按索引设置图标位置（像素坐标，需与 ListView 同一坐标空间）。</summary>
    public void SetPosition(int index, int x, int y)
    {
        IntPtr listView = FindListView();
        long packed = ((long)(y & 0xFFFF) << 16) | (long)(x & 0xFFFF);
        SendMessage(listView, LVM_SETITEMPOSITION, (IntPtr)index, (IntPtr)packed);
    }
}

/// <summary>桌面 ListView 中的实时图标（Index 为当前枚举序号，仅当次有效）。</summary>
public sealed record DesktopIcon(int Index, string Name, int X, int Y);
