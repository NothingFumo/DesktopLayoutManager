# 读取当前桌面 ListView 图标真实位置（复用文档脚本五的逻辑）
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public static class LiveIconProbe
{
    const uint LVM_FIRST = 0x1000;
    const uint LVM_GETITEMCOUNT = LVM_FIRST + 4;
    const uint LVM_GETITEMPOSITION = LVM_FIRST + 16;
    const uint LVM_GETITEMTEXTW = LVM_FIRST + 115;
    const uint VMOP = 0x0008, VMREAD = 0x0010, VMWRITE = 0x0020, QUERY = 0x0400;
    const uint COMMIT = 0x1000, RESERVE = 0x2000, RELEASE = 0x8000, RW = 0x04;
    const uint LVIF_TEXT = 0x0001;

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X; public int Y; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct LVITEM
    {
        public uint mask; public int iItem; public int iSubItem; public uint state;
        public uint stateMask; public IntPtr pszText; public int cchTextMax;
        public int iImage; public IntPtr lParam; public int iIndent;
        public int iGroupId; public uint cColumns; public IntPtr puColumns; public IntPtr piColFmt; public int iGroup;
    }
    delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string n);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr d);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint a, bool i, uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr VirtualAllocEx(IntPtr p, IntPtr a, UIntPtr s, uint t, uint pr);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool VirtualFreeEx(IntPtr p, IntPtr a, UIntPtr s, uint t);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteProcessMemory(IntPtr p, IntPtr a, byte[] b, int s, out IntPtr w);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool ReadProcessMemory(IntPtr p, IntPtr a, byte[] b, int s, out IntPtr r);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    static IntPtr ListView()
    {
        IntPtr defView = FindWindowEx(FindWindow("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView == IntPtr.Zero) EnumWindows((h, x) => {
            var c = FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (c != IntPtr.Zero) { defView = c; return false; }
            return true;
        }, IntPtr.Zero);
        if (defView == IntPtr.Zero) throw new Exception("SHELLDLL_DefView not found");
        var lv = FindWindowEx(defView, IntPtr.Zero, "SysListView32", "FolderView");
        if (lv == IntPtr.Zero) lv = FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
        if (lv == IntPtr.Zero) throw new Exception("SysListView32 not found");
        return lv;
    }

    public static string[] Read()
    {
        var lv = ListView();
        uint pid;
        GetWindowThreadProcessId(lv, out pid);
        var proc = OpenProcess(VMOP | VMREAD | VMWRITE | QUERY, false, pid);
        if (proc == IntPtr.Zero) throw new Exception("OpenProcess failed: " + Marshal.GetLastWin32Error());
        int itemSize = Marshal.SizeOf(typeof(LVITEM));
        int textBytes = 2048, pointSize = Marshal.SizeOf(typeof(POINT));
        IntPtr remote = VirtualAllocEx(proc, IntPtr.Zero, (UIntPtr)(itemSize + textBytes + pointSize), COMMIT | RESERVE, RW);
        try
        {
            IntPtr written; IntPtr read;
            var remoteText = IntPtr.Add(remote, itemSize);
            var remotePoint = IntPtr.Add(remoteText, textBytes);
            int count = SendMessage(lv, LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero).ToInt32();
            var lines = new List<string>();
            for (int i = 0; i < count; i++)
            {
                var item = new LVITEM { mask = LVIF_TEXT, iItem = i, iSubItem = 0, pszText = remoteText, cchTextMax = textBytes / 2 };
                var local = Marshal.AllocHGlobal(itemSize);
                try { Marshal.StructureToPtr(item, local, false); var b = new byte[itemSize]; Marshal.Copy(local, b, 0, itemSize); WriteProcessMemory(proc, remote, b, b.Length, out written); }
                finally { Marshal.FreeHGlobal(local); }
                SendMessage(lv, LVM_GETITEMTEXTW, (IntPtr)i, remote);
                var tb = new byte[textBytes];
                ReadProcessMemory(proc, remoteText, tb, tb.Length, out read);
                var name = Encoding.Unicode.GetString(tb).Split('\0')[0];
                SendMessage(lv, LVM_GETITEMPOSITION, (IntPtr)i, remotePoint);
                var pb = new byte[pointSize];
                ReadProcessMemory(proc, remotePoint, pb, pb.Length, out read);
                int x = BitConverter.ToInt32(pb, 0), y = BitConverter.ToInt32(pb, 4);
                lines.Add(i + "\t" + x + "\t" + y + "\t" + name);
            }
            return lines.ToArray();
        }
        finally { VirtualFreeEx(proc, remote, UIntPtr.Zero, RELEASE); CloseHandle(proc); }
    }
}
'@
$lines = [LiveIconProbe]::Read()
$lines | Set-Content -LiteralPath 'D:/workspace/DesktopLayoutManager/samples/live-positions.txt' -Encoding UTF8
"count=$($lines.Count)"
$lines | Select-Object -First 20