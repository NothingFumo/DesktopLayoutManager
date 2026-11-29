# 从源图生成多尺寸 .ico：先四边同量裁剪（最大空白），再生成 16-256px PNG 帧
param(
    [string]$Source = (Join-Path $PSScriptRoot '..\samples\app-icon.png'),
    [string]$Output = (Join-Path $PSScriptRoot '..\src\DesktopLayoutManager.App.Wpf\Assets\app.ico'),
    # 光学留白：紧边方向占画布的比例（0.04 = 每边 4%，Windows 图标惯例）
    [double]$PaddingRatio = 0.04,
    [switch]$NoCrop
)
Add-Type -AssemblyName System.Drawing

$srcImage = [System.Drawing.Bitmap]::FromFile($Source)
$w = $srcImage.Width; $h = $srcImage.Height

if (-not $NoCrop) {
    # 读全部像素（BGRA），统计内容包围盒（非背景像素）
    $rect = New-Object System.Drawing.Rectangle(0, 0, $w, $h)
    $data = $srcImage.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $bytes = $data.Stride * $h
    $buf = New-Object byte[] $bytes
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $buf, 0, $bytes)
    $srcImage.UnlockBits($data)

    # 背景判定：RGB 均 < 24（近黑）视为空白
    $minX = $w; $minY = $h; $maxX = -1; $maxY = -1
    for ($y = 0; $y -lt $h; $y++) {
        $row = $y * $data.Stride
        for ($x = 0; $x -lt $w; $x++) {
            $i = $row + $x * 4
            $b = $buf[$i]; $g = $buf[$i + 1]; $r = $buf[$i + 2]
            $a = $buf[$i + 3]
            if ($a -gt 16 -and ($r -ge 24 -or $g -ge 24 -or $b -ge 24)) {
                if ($x -lt $minX) { $minX = $x }
                if ($y -lt $minY) { $minY = $y }
                if ($x -gt $maxX) { $maxX = $x }
                if ($y -gt $maxY) { $maxY = $y }
            }
        }
    }

    if ($maxX -ge 0) {
        # 逐边裁剪到内容包围盒，再以内容中心补成正方形（透明填充）：
        # 紧边方向边距为 0，另一方向对称留白，且不拉伸画面。
        $contentW = $maxX - $minX + 1
        $contentH = $maxY - $minY + 1
        $side = [Math]::Max($contentW, $contentH)
        # 留白：把内容缩到画布的 (1 - 2*ratio)，紧边两侧各留 ratio
        if ($PaddingRatio -gt 0 -and $PaddingRatio -lt 0.45) {
            $side = [int][Math]::Ceiling($side / (1 - 2 * $PaddingRatio))
        }
        if ($side -gt [Math]::Min($w, $h)) { $side = [Math]::Min($w, $h) }
        $centerX = [int][Math]::Floor(($minX + $maxX) / 2)
        $centerY = [int][Math]::Floor(($minY + $maxY) / 2)
        $cropX = $centerX - [int][Math]::Floor($side / 2)
        $cropY = $centerY - [int][Math]::Floor($side / 2)
        if ($cropX -lt 0) { $cropX = 0 }
        if ($cropY -lt 0) { $cropY = 0 }
        if ($cropX + $side -gt $w) { $cropX = $w - $side }
        if ($cropY + $side -gt $h) { $cropY = $h - $side }

        Write-Output "内容包围盒: L$minX T$minY R$($w - 1 - $maxX) B$($h - 1 - $maxY) → 裁剪 ${side}x${side} @ ($cropX,$cropY)"
        $cropped = New-Object System.Drawing.Bitmap($side, $side, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [System.Drawing.Graphics]::FromImage($cropped)
        $g.Clear([System.Drawing.Color]::Transparent)
        $g.DrawImage($srcImage, (New-Object System.Drawing.Rectangle(0, 0, $side, $side)),
            (New-Object System.Drawing.Rectangle($cropX, $cropY, $side, $side)),
            [System.Drawing.GraphicsUnit]::Pixel)
        $g.Dispose()
        $srcImage.Dispose()
        $srcImage = $cropped
    } else {
        Write-Output "未检测到内容，跳过裁剪"
    }
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$frames = @()
foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.DrawImage($srcImage, 0, 0, $s, $s)
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $frames += ,@($s, $ms.ToArray())
    $bmp.Dispose()
    $ms.Dispose()
}
$srcImage.Dispose()

$ms = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($ms)
$bw.Write([uint16]0)
$bw.Write([uint16]1)
$bw.Write([uint16]$frames.Count)
$offset = 6 + 16 * $frames.Count
foreach ($f in $frames) {
    $s = $f[0]; $data = $f[1]
    $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]32)
    $bw.Write([uint32]$data.Length)
    $bw.Write([uint32]$offset)
    $offset += $data.Length
}
foreach ($f in $frames) {
    $bw.Write([byte[]]$f[1])
}
$bw.Flush()
$dir = Split-Path $Output -Parent
New-Item -ItemType Directory -Path $dir -Force | Out-Null
[System.IO.File]::WriteAllBytes($Output, $ms.ToArray())
$bw.Dispose(); $ms.Dispose()
$len = (Get-Item $Output).Length
Write-Output "已生成 $Output ($len 字节, $($frames.Count) 帧)"
