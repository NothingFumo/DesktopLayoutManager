# 桌面图标特征提取：非白率/主色调/尺寸（物理像素）
Add-Type -AssemblyName System.Drawing
$bmp = New-Object System.Drawing.Bitmap(1920, 1080)
$g = [System.Drawing.Graphics]::FromImage($bmp)
# 桌面可能跨屏，主屏 1536x864 @ (0,0)；双屏扩展 1920x1200 @ (1920,-120)
$g.CopyFromScreen(0, 0, 0, 0, [System.Drawing.Size]::new(1536, 864))
$g.Dispose()

function Get-IconFeature([string]$name, [int]$x, [int]$y) {
    # 采样 60x60 物理区域（图标中心约在格 +30,+55）
    $nonWhite = 0; $samples = 0
    $hueHist = @{}
    $rSum = 0; $gSum = 0; $bSum = 0; $colored = 0
    for ($dy = 15; $dy -lt 75; $dy += 3) {
        for ($dx = 15; $dx -lt 75; $dx += 3) {
            $px = $x + $dx; $py = $y + $dy
            if ($px -ge 0 -and $px -lt 1536 -and $py -ge 0 -and $py -lt 864) {
                $c = $bmp.GetPixel($px, $py)
                if ($c.R -lt 245 -or $c.G -lt 245 -or $c.B -lt 245) {
                    $nonWhite++
                    $h = [Math]::Round($c.GetHue())
                    $bucket = [Math]::Floor($h / 30) * 30
                    if ($hueHist.ContainsKey($bucket)) { $hueHist[$bucket]++ } else { $hueHist[$bucket] = 1 }
                    $rSum += $c.R; $gSum += $c.G; $bSum += $c.B
                    $colored++
                }
                $samples++
            }
        }
    }
    $pct = if ($samples -gt 0) { [Math]::Round(100 * $nonWhite / $samples) } else { 0 }
    $top = $hueHist.GetEnumerator() | Sort-Object Value -Descending | Select-Object -First 3
    $hueStr = ($top | ForEach-Object { "$($_.Key)-$($_.Value)" }) -join ' '
    $avg = if ($colored -gt 0) { "R$([Math]::Round($rSum/$colored)) G$([Math]::Round($gSum/$colored)) B$([Math]::Round($bSum/$colored))" } else { "n/a" }
    "$name 屏($x,$y) 非白=$pct% 主色相: $hueStr 平均色: $avg"
}

Get-IconFeature '此电脑' 23 122
Get-IconFeature '回收站' 23 233
Get-IconFeature '控制面板' 23 344
Get-IconFeature 'CS2' 213 677
Get-IconFeature 'Wallpaper' 403 677
$bmp.Dispose()
