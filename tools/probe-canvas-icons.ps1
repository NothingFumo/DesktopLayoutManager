# 画布图标特征提取（DPI 校正 + 色相直方图），与桌面对比
param([int]$Dpi = 120)
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing

$scale = $Dpi / 96.0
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

$bmp = New-Object System.Drawing.Bitmap($ow, $oh)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($ox, $oy, 0, 0, $bmp.Size)
$g.Dispose()

function Get-CanvasIcon([string]$name, [int]$col, [int]$row) {
    $px = [int]((8 + 23 + $col * 95) * $scale)
    $py = [int]((8 + 122 + $row * 111) * $scale)
    if ($px + 80 -gt $ow -or $py + 80 -gt $oh) { "$name 格($col,$row) 视口外"; return }
    # 中心区 = 图标区（±20px 物理），角落 = 纯背景
    $centerAvg = @{}; $cornerAvg = @{}; $centerN = 0; $cornerN = 0
    for ($dy = 25; $dy -lt 65; $dy += 3) {
        for ($dx = 25; $dx -lt 65; $dx += 3) {
            $x = $px + $dx; $y = $py + $dy
            if ($x -lt $ow -and $y -lt $oh) {
                $c = $bmp.GetPixel($x, $y)
                $centerAvg.R += $c.R; $centerAvg.G += $c.G; $centerAvg.B += $c.B; $centerN++
            }
        }
    }
    foreach ($pt in @(@(12, 12), @(95, 12), @(12, 100), @(95, 100))) {
        $x = $px + $pt[0]; $y = $py + $pt[1]
        if ($x -lt $ow -and $y -lt $oh) {
            $c = $bmp.GetPixel($x, $y)
            $cornerAvg.R += $c.R; $cornerAvg.G += $c.G; $cornerAvg.B += $c.B; $cornerN++
        }
    }
    $ca = if ($centerN -gt 0) { "R$([Math]::Round($centerAvg.R/$centerN)) G$([Math]::Round($centerAvg.G/$centerN)) B$([Math]::Round($centerAvg.B/$centerN))" } else { "n/a" }
    $ka = if ($cornerN -gt 0) { "R$([Math]::Round($cornerAvg.R/$cornerN)) G$([Math]::Round($cornerAvg.G/$cornerN)) B$([Math]::Round($cornerAvg.B/$cornerN))" } else { "n/a" }
    $diff = if ($centerN -gt 0 -and $cornerN -gt 0) {
        [Math]::Abs($centerAvg.R/$centerN - $cornerAvg.R/$cornerN) + [Math]::Abs($centerAvg.G/$centerN - $cornerAvg.G/$cornerN) + [Math]::Abs($centerAvg.B/$centerN - $cornerAvg.B/$cornerN)
    } else { -1 }
    "$name 格($col,$row) 中心=$ca 角落=$ka 差异=$([Math]::Round($diff))"
}

Get-CanvasIcon '此电脑' 0 0
Get-CanvasIcon '回收站' 0 1
Get-CanvasIcon '控制面板' 0 2
Get-CanvasIcon 'IntelliJ' 1 1
Get-CanvasIcon 'CS2' 2 4

# 保存此电脑格放大图供视觉检查
$cx = [int]((8 + 23) * $scale); $cy = [int]((8 + 122) * $scale)
$cell = New-Object System.Drawing.Bitmap(160, 160)
$cg = [System.Drawing.Graphics]::FromImage($cell)
$cg.CopyFromScreen($ox + $cx, $oy + $cy, 0, 0, [System.Drawing.Size]::new(160, 160))
$cg.Dispose()
$cell.Save('D:/tmp/canvas-cell-thispc.png', [System.Drawing.Imaging.ImageFormat]::Png)
$cell.Dispose()
'已保存 D:/tmp/canvas-cell-thispc.png'
$bmp.Dispose()
