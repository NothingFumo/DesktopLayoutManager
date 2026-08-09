# DPI 校正的画布格采样（UIA 逻辑 → 物理 ×1.25）
param([int]$Dpi = 120)
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing

$scale = $Dpi / 96.0
$proc = Get-Process DesktopLayoutManager.App | Select-Object -First 1
$win = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst(
    [System.Windows.Automation.TreeScope]::Children,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, 'DesktopLayoutManager - 桌面布局管理')))
$canvas = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, '图标画布')))
$cr = $canvas.Current.BoundingRectangle
$ox = [int]($cr.X * $scale); $oy = [int]($cr.Y * $scale)
$ow = [int]($cr.Width * $scale); $oh = [int]($cr.Height * $scale)
Write-Output "画布: UIA($($cr.X),$($cr.Y) $($cr.Width)x$($cr.Height)) → 物理($ox,$oy $($ow)x$($oh)) 缩放 $scale"

$bmp = New-Object System.Drawing.Bitmap($ow, $oh)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($ox, $oy, 0, 0, $bmp.Size)
$g.Dispose()

# 格(col,row) 的画布 DIP 原点 (31+95c, 130+111r) → 物理
$cells = @(@(0,0,'此电脑'), @(0,1,'回收站'), @(0,2,'控制面板'), @(1,1,'IntelliJ'), @(2,4,'CS2'))
foreach ($cell in $cells) {
    $px = [int]((8 + 23 + $cell[0] * 95) * $scale)
    $py = [int]((8 + 122 + $cell[1] * 111) * $scale)
    if ($px -lt 0 -or $px -gt $ow -or $py -lt 0 -or $py -gt $oh) {
        "$($cell[2]) 格($($cell[0]),$($cell[1])) 画布物理($px,$py) 视口外"
        continue
    }
    $colored = 0; $dark = 0; $samples = 0
    for ($dy = 20; $dy -lt 80; $dy += 4) {
        for ($dx = 20; $dx -lt 75; $dx += 4) {
            $x = $px + $dx; $y = $py + $dy
            if ($x -lt $ow -and $y -lt $oh) {
                $c = $bmp.GetPixel($x, $y)
                if ($c.R -lt 245 -or $c.G -lt 245 -or $c.B -lt 245) { $colored++ }
                if ($c.R -lt 200 -or $c.G -lt 200 -or $c.B -lt 200) { $dark++ }
                $samples++
            }
        }
    }
    $pct = if ($samples -gt 0) { [Math]::Round(100 * $colored / $samples) } else { 0 }
    $dkt = if ($samples -gt 0) { [Math]::Round(100 * $dark / $samples) } else { 0 }
    "$($cell[2]) 格($($cell[0]),$($cell[1])) 物理($px,$py) 有色=$pct% 深色=$dkt%"
}
$bmp.Dispose()
