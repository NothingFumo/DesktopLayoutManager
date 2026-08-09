# 验证 .url 与 CLSID 的完整图标链路：SYSICONINDEX → SHGetImageList → ImageList_GetIcon
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class SysListProbe {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct SHFILEINFO { public IntPtr hIcon; public int iIcon; public uint dwAttributes; [MarshalAs(UnmanagedType.ByValTStr, SizeConst=260)] public string szDisplayName; [MarshalAs(UnmanagedType.ByValTStr, SizeConst=80)] public string szTypeName; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct SHSTOCKICONINFO { public uint cbSize; public IntPtr hIcon; public int iSysImageIndex; public int iIcon; [MarshalAs(UnmanagedType.ByValTStr, SizeConst=260)] public string szPath; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);
    [DllImport("shell32.dll")] public static extern int SHGetStockIconInfo(uint siid, uint uFlags, ref SHSTOCKICONINFO psii);
    [DllImport("shell32.dll")] public static extern int SHGetImageList(int iImageList, ref Guid riid, out IntPtr ppv);
    [DllImport("comctl32.dll")] public static extern IntPtr ImageList_GetIcon(IntPtr himl, int i, uint flags);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
    public static string ProbeFile(string path) {
        var fi = new SHFILEINFO();
        IntPtr r = SHGetFileInfo(path, 0, ref fi, (uint)Marshal.SizeOf(typeof(SHFILEINFO)), 0x4000);
        if (r == IntPtr.Zero) return "SHGetFileInfo 失败";
        return ProbeIndex(fi.iIcon);
    }
    public static string ProbeStock(uint stockId) {
        var info = new SHSTOCKICONINFO();
        info.cbSize = (uint)Marshal.SizeOf(typeof(SHSTOCKICONINFO));
        info.szPath = "";
        int r = SHGetStockIconInfo(stockId, 0x4000, ref info);
        if (r != 0) return "SHGetStockIconInfo 失败 " + r;
        return ProbeIndex(info.iSysImageIndex);
    }
    private static string ProbeIndex(int index) {
        Guid iid = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");
        IntPtr list;
        int hr = SHGetImageList(0, ref iid, out list);
        if (hr != 0 || list == IntPtr.Zero) return "SHGetImageList 失败 " + hr;
        IntPtr icon = ImageList_GetIcon(list, index, 1);
        string result = "index=" + index + " hIcon=" + icon;
        if (icon != IntPtr.Zero) DestroyIcon(icon);
        return result;
    }
}
'@
$d = [Environment]::GetFolderPath('Desktop')
$c = [Environment]::GetFolderPath('CommonDesktopDirectory')
Write-Output '--- .url 文件 ---'
Get-ChildItem $d, $c -Filter '*.url' -ErrorAction SilentlyContinue | ForEach-Object {
    $p = [SysListProbe]::ProbeFile($_.FullName)
    "  '$($_.Name)' => $p"
}
Write-Output '--- 系统图标 ---'
foreach ($pair in @(@(3, '此电脑'), @(5, '回收站'), @(8, '控制面板'))) {
    $p = [SysListProbe]::ProbeStock($pair[0])
    "  $($pair[1]) => $p"
}
Write-Output '--- 普通 .lnk 样本 ---'
Get-ChildItem $d -Filter '*.lnk' -ErrorAction SilentlyContinue | Select-Object -First 3 | ForEach-Object {
    $p = [SysListProbe]::ProbeFile($_.FullName)
    "  '$($_.Name)' => $p"
}
