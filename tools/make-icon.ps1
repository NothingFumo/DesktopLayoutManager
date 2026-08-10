# 从源图生成多尺寸 .ico：先四边同量裁剪（最大空白），再生成 16-256px PNG 帧
param(
    [string]$Source = 'C:\Users\Lenovo\Desktop\a.png',
    [string]$Output = 'D:/workspace/DesktopLayoutManager/src/DesktopLayoutManager.App/Assets/app.ico',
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
        $left = $minX; $top = $minY
        $right = $w - 1 - $maxX; $bottom = $h - 1 - $maxY
        # 四边同量裁剪：取最小边距（保证不裁到内容，且最大化去掉空白）
        $crop = [Math]::Min([Math]::Min($left, $top), [Math]::Min($right, $bottom))
        if ($crop -gt 0) {
            Write-Output "内容包围盒: L$left T$top R$right B$bottom → 裁剪量 $crop px（四边同量）"
            $newW = $w - 2 * $crop; $newH = $h - 2 * $crop
            $cropped = New-Object System.Drawing.Bitmap($newW, $newH, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
            $g = [System.Drawing.Graphics]::FromImage($cropped)
            $g.DrawImage($srcImage, (New-Object System.Drawing.Rectangle(0, 0, $newW, $newH)),
                (New-Object System.Drawing.Rectangle($crop, $crop, $newW, $newH)),
                [System.Drawing.GraphicsUnit]::Pixel)
            $g.Dispose()
            $srcImage.Dispose()
            $srcImage = $cropped
        } else {
            Write-Output "内容已贴边（最小边距 0），不裁剪"
        }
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
