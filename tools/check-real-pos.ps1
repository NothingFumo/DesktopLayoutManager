# 桌面截图：定位左上角图标（此电脑）的实际屏幕位置
Add-Type -AssemblyName System.Drawing
$bmp = New-Object System.Drawing.Bitmap(1536, 864)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen(0, 0, 0, 0, $bmp.Size)
$g.Dispose()

# 扫描左上角区域 (0..500, 80..400) 找图标块（非桌面背景的彩色区域）
$minX = 9999; $minY = 9999; $maxX = -1; $maxY = -1
for ($y = 80; $y -lt 400; $y += 3) {
    for ($x = 0; $x -lt 600; $x += 3) {
        $c = $bmp.GetPixel($x, $y)
        # 桌面背景通常是纯色（壁纸）；找与背景差异大的区域
        $sat = [Math]::Abs([int]$c.R - [int]$c.B)
        $lum = ($c.R + $c.G + $c.B) / 3
        if ($sat -gt 25 -or $lum -gt 180) {
            if ($x -lt $minX) { $minX = $x }
            if ($y -lt $minY) { $minY = $y }
            if ($x -gt $maxX) { $maxX = $x }
            if ($y -gt $maxY) { $maxY = $y }
        }
    }
}
Write-Output "左上角图标区域: X $minX..$maxX, Y $minY..$maxY"
# 此电脑图标中心估算
if ($minX -lt 9999) { Write-Output "第一个图标中心 ≈ ($(($minX + $maxX) / 2), $(($minY + $maxY) / 2))" }
$bmp.Dispose()

# 同时读 ListView 此电脑位置
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class LvPosProbe {
    const uint LVM_FIRST = 0x1000, LVM_GETITEMCOUNT = LVM_FIRST + 4, LVM_GETITEMPOSITION = LVM_FIRST + 16, LVM_GETITEMTEXTW = LVM_FIRST + 115;
    const uint VMOP = 0x8, VMREAD = 0x10, VMWRITE = 0x20, QUERY = 0x400, COMMIT = 0x1000, RESERVE = 0x2000, RELEASE = 0x8000, RW = 0x4, LVIF_TEXT = 0x1;
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X; public int Y; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct LVITEM { public uint mask; public int iItem; public int iSubItem; public uint state; public uint stateMask; public IntPtr pszText; public int cchTextMax; public int iImage; public IntPtr lParam; public int iIndent; public int iGroupId; public uint cColumns; public IntPtr puColumns; public IntPtr piColFmt; public int iGroup; }
    delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string c, string n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string n);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint a, bool i, uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr VirtualAllocEx(IntPtr p, IntPtr a, UIntPtr s, uint t, uint pr);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool VirtualFreeEx(IntPtr p, IntPtr a, UIntPtr s, uint t);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteProcessMemory(IntPtr p, IntPtr a, byte[] b, int s, out IntPtr w);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool ReadProcessMemory(IntPtr p, IntPtr a, byte[] b, int s, out IntPtr r);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    public static string Read() {
        IntPtr defView = FindWindowEx(FindWindow("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView == IntPtr.Zero) { EnumWindows((h, l) => { IntPtr c = FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null); if (c != IntPtr.Zero) { defView = c; return false; } return true; }, IntPtr.Zero); }
        IntPtr lv = FindWindowEx(defView, IntPtr.Zero, "SysListView32", "FolderView");
        if (lv == IntPtr.Zero) lv = FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
        uint pid; GetWindowThreadProcessId(lv, out pid);
        IntPtr proc = OpenProcess(VMOP | VMREAD | VMWRITE | QUERY, false, pid);
        int itemSize = Marshal.SizeOf(typeof(LVITEM)), textBytes = 2048, pointSize = Marshal.SizeOf(typeof(POINT));
        IntPtr remote = VirtualAllocEx(proc, IntPtr.Zero, (UIntPtr)(itemSize + textBytes + pointSize), COMMIT | RESERVE, RW);
        IntPtr remoteText = IntPtr.Add(remote, itemSize);
        IntPtr remotePoint = IntPtr.Add(remoteText, textBytes);
        int count = SendMessage(lv, LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero).ToInt32();
        for (int i = 0; i < count; i++) {
            var item = new LVITEM { mask = LVIF_TEXT, iItem = i, pszText = remoteText, cchTextMax = textBytes / 2 };
            IntPtr local = Marshal.AllocHGlobal(itemSize);
            try { Marshal.StructureToPtr(item, local, false); byte[] b = new byte[itemSize]; Marshal.Copy(local, b, 0, itemSize); IntPtr w; WriteProcessMemory(proc, remote, b, b.Length, out w); }
            finally { Marshal.FreeHGlobal(local); }
            SendMessage(lv, LVM_GETITEMTEXTW, (IntPtr)i, remote);
            byte[] tb = new byte[textBytes]; IntPtr rd; ReadProcessMemory(proc, remoteText, tb, tb.Length, out rd);
            string name = Encoding.Unicode.GetString(tb).Split('\0')[0];
            if (name.Contains("此电脑")) {
                SendMessage(lv, LVM_GETITEMPOSITION, (IntPtr)i, remotePoint);
                byte[] pb = new byte[pointSize]; IntPtr r2; ReadProcessMemory(proc, remotePoint, pb, pb.Length, out r2);
                int x = BitConverter.ToInt32(pb, 0), y = BitConverter.ToInt32(pb, 4);
                string r = "此电脑 ListView 位置: (" + x + "," + y + ") 格(" + (x - 23) / 95 + "," + (y - 122) / 111 + ")\n";
                for (int j = 0; j < count; j++) {
                    var item2 = new LVITEM { mask = LVIF_TEXT, iItem = j, pszText = remoteText, cchTextMax = textBytes / 2 };
                    IntPtr local2 = Marshal.AllocHGlobal(itemSize);
                    try { Marshal.StructureToPtr(item2, local2, false); byte[] b2 = new byte[itemSize]; Marshal.Copy(local2, b2, 0, itemSize); IntPtr w2; WriteProcessMemory(proc, remote, b2, b2.Length, out w2); }
                    finally { Marshal.FreeHGlobal(local2); }
                    SendMessage(lv, LVM_GETITEMTEXTW, (IntPtr)j, remote);
                    byte[] tb2 = new byte[textBytes]; IntPtr rd2; ReadProcessMemory(proc, remoteText, tb2, tb2.Length, out rd2);
                    string nm = Encoding.Unicode.GetString(tb2).Split('\0')[0];
                    SendMessage(lv, LVM_GETITEMPOSITION, (IntPtr)j, remotePoint);
                    byte[] pb2 = new byte[pointSize]; IntPtr r3; ReadProcessMemory(proc, remotePoint, pb2, pb2.Length, out r3);
                    int x2 = BitConverter.ToInt32(pb2, 0), y2 = BitConverter.ToInt32(pb2, 4);
                    r += j + ": " + nm + " (" + x2 + "," + y2 + ")\n";
                }
                return r;
            }
        }
        return "未找到";
    }
}
'@
Write-Output ([LvPosProbe]::Read())

# 像素验证：候选位置是否有图标内容
$bmp2 = New-Object System.Drawing.Bitmap(1536, 864)
$g2 = [System.Drawing.Graphics]::FromImage($bmp2)
$g2.CopyFromScreen(0, 0, 0, 0, $bmp2.Size)
$g2.Dispose()
foreach ($pos in @(@(23,122,'ListView格0,0'), @(118,233,'PIDL格1,1'))) {
    $colored = 0
    for ($dy = 10; $dy -lt 70; $dy += 4) {
        for ($dx = 10; $dx -lt 70; $dx += 4) {
            $x = $pos[0] + $dx; $y = $pos[1] + $dy
            if ($x -lt 1536 -and $y -lt 864) {
                $c = $bmp2.GetPixel($x, $y)
                if ($c.R -lt 245 -or $c.G -lt 245 -or $c.B -lt 245) { $colored++ }
            }
        }
    }
    "$($pos[2]) 屏($($pos[0]),$($pos[1])) 有色采样=$colored"
}
$bmp2.Dispose()
