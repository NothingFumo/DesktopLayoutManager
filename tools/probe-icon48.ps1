# 精确复现应用提取路径：SHGetFileInfo(EXTRALARGE 0x102) → Icon.FromHandle → ToBitmap → PNG → 非白统计
# 对比 32px(默认 SHGFI_ICON 0x100) 与 48px(EXTRALARGE 0x102)
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class IconProbe48 {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct SHFILEINFO {
        public IntPtr hIcon; public int iIcon; public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct SHSTOCKICONINFO {
        public uint cbSize; public IntPtr hIcon; public int iSysImageIndex; public int iIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szPath;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);
    [DllImport("shell32.dll")]
    public static extern int SHGetStockIconInfo(uint siid, uint uFlags, ref SHSTOCKICONINFO psii);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr hIcon);
}
'@

function Test-Icon([string]$name, [string]$path, [uint32]$flags) {
    $fi = New-Object IconProbe48+SHFILEINFO
    $fi.szDisplayName = ""; $fi.szTypeName = ""
    $r = [IconProbe48]::SHGetFileInfo($path, 0, [ref]$fi, [System.Runtime.InteropServices.Marshal]::SizeOf($fi), $flags)
    if ($r -eq [IntPtr]::Zero -or $fi.hIcon -eq [IntPtr]::Zero) {
        "$name : 提取失败"
        return
    }
    try {
        $icon = [System.Drawing.Icon]::FromHandle($fi.hIcon)
        $bmp = $icon.ToBitmap()
        $nonWhite = 0; $samples = 0; $alpha0 = 0
        for ($y = 0; $y -lt $bmp.Height; $y += 2) {
            for ($x = 0; $x -lt $bmp.Width; $x += 2) {
                $c = $bmp.GetPixel($x, $y)
                if ($c.A -eq 0) { $alpha0++ }
                if ($c.R -lt 245 -or $c.G -lt 245 -or $c.B -lt 245) { $nonWhite++ }
                $samples++
            }
        }
        $pct = if ($samples -gt 0) { [Math]::Round(100 * $nonWhite / $samples) } else { 0 }
        $a0 = if ($samples -gt 0) { [Math]::Round(100 * $alpha0 / $samples) } else { 0 }
        "$name ($($bmp.Width)x$($bmp.Height)) 非白=$pct% 全透明=$a0%"
        $bmp.Dispose(); $icon.Dispose()
    } finally {
        [IconProbe48]::DestroyIcon($fi.hIcon) | Out-Null
    }
}

$desk = [Environment]::GetFolderPath('Desktop')
$common = [Environment]::GetFolderPath('CommonDesktopDirectory')

# CS2 / Wallpaper 快捷方式（.lnk / .url）
Test-Icon 'CS2.url' "$desk\Counter-Strike 2.url" 0x100
Test-Icon 'CS2.url EXTRALARGE' "$desk\Counter-Strike 2.url" 0x102
Test-Icon 'Wallpaper.url' "$desk\Wallpaper Engine：壁纸引擎.url" 0x100
Test-Icon 'Wallpaper.url EXTRALARGE' "$desk\Wallpaper Engine：壁纸引擎.url" 0x102

# 系统项 stock（应用路径：SHGSI_SYSICONINDEX → SHIL_EXTRALARGE 图像列表 → 48px）
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class ImageListProbe {
    [DllImport("shell32.dll")] public static extern int SHGetImageList(int iImageList, ref Guid riid, out IntPtr ppv);
    [DllImport("comctl32.dll")] public static extern IntPtr ImageList_GetIcon(IntPtr himl, int i, uint flags);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr hIcon);
}
'@
function Test-Stock([string]$name, [uint32]$stockId, [int]$listType) {
    $si = New-Object IconProbe48+SHSTOCKICONINFO
    $si.cbSize = [System.Runtime.InteropServices.Marshal]::SizeOf($si); $si.szPath = ""
    $rc = [IconProbe48]::SHGetStockIconInfo($stockId, 0x4000, [ref]$si)
    if ($rc -ne 0) { "$name : stock 失败 rc=$rc"; return }
    $iid = [Guid]'46EB5926-582E-4017-9FDF-E8998DAA0950'
    $list = [IntPtr]::Zero
    if ([ImageListProbe]::SHGetImageList($listType, [ref]$iid, [ref]$list) -ne 0 -or $list -eq [IntPtr]::Zero) { "$name : 图像列表失败"; return }
    $h = [ImageListProbe]::ImageList_GetIcon($list, $si.iSysImageIndex, 1)
    if ($h -eq [IntPtr]::Zero) { "$name : GetIcon 失败"; return }
    try {
        $icon = [System.Drawing.Icon]::FromHandle($h)
        $bmp = $icon.ToBitmap()
        $nonWhite = 0; $samples = 0; $alpha0 = 0
        for ($y = 0; $y -lt $bmp.Height; $y += 2) {
            for ($x = 0; $x -lt $bmp.Width; $x += 2) {
                $c = $bmp.GetPixel($x, $y)
                if ($c.A -eq 0) { $alpha0++ }
                if ($c.R -lt 245 -or $c.G -lt 245 -or $c.B -lt 245) { $nonWhite++ }
                $samples++
            }
        }
        $pct = if ($samples -gt 0) { [Math]::Round(100 * $nonWhite / $samples) } else { 0 }
        $a0 = if ($samples -gt 0) { [Math]::Round(100 * $alpha0 / $samples) } else { 0 }
        "$name ($($bmp.Width)x$($bmp.Height)) 非白=$pct% 全透明=$a0%"
        $bmp.Dispose(); $icon.Dispose()
    } finally { [ImageListProbe]::DestroyIcon($h) | Out-Null }
}
Test-Stock '此电脑 stock LARGE(0)' 0x3 0
Test-Stock '此电脑 stock EXTRALARGE(2)' 0x3 2
Test-Stock '回收站 stock EXTRALARGE(2)' 0x5 2
Test-Stock '控制面板 stock EXTRALARGE(2)' 0x8 2

# 对照：应用兜底路径（SHGFI_SYSICONINDEX → SHIL_LARGE）对 CS2
$fi2 = New-Object IconProbe48+SHFILEINFO
$fi2.szDisplayName = ""; $fi2.szTypeName = ""
$r2 = [IconProbe48]::SHGetFileInfo("$desk\Counter-Strike 2.url", 0, [ref]$fi2, [System.Runtime.InteropServices.Marshal]::SizeOf($fi2), 0x4000)
if ($r2 -ne [IntPtr]::Zero) {
    $iid2 = [Guid]'46EB5926-582E-4017-9FDF-E8998DAA0950'
    $list2 = [IntPtr]::Zero
    [ImageListProbe]::SHGetImageList(0, [ref]$iid2, [ref]$list2) | Out-Null
    $h2 = [ImageListProbe]::ImageList_GetIcon($list2, $fi2.iIcon, 1)
    if ($h2 -ne [IntPtr]::Zero) {
        try {
            $icon2 = [System.Drawing.Icon]::FromHandle($h2)
            $bmp2 = $icon2.ToBitmap()
            $nw = 0; $sm = 0
            for ($y = 0; $y -lt $bmp2.Height; $y += 2) { for ($x = 0; $x -lt $bmp2.Width; $x += 2) { $c = $bmp2.GetPixel($x, $y); if ($c.R -lt 245 -or $c.G -lt 245 -or $c.B -lt 245) { $nw++ }; $sm++ } }
            "CS2 兜底(SYSICONINDEX→SHIL_LARGE) ($($bmp2.Width)x$($bmp2.Height)) 非白=$([Math]::Round(100*$nw/$sm))%"
            $bmp2.Dispose(); $icon2.Dispose()
        } finally { [ImageListProbe]::DestroyIcon($h2) | Out-Null }
    }
}
