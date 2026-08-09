# 提取当前用户桌面 IconLayouts 二进制与视图状态到 samples/
$ErrorActionPreference = 'Stop'
$key = 'HKCU:\Software\Microsoft\Windows\Shell\Bags\1\Desktop'
$outDir = Join-Path $PSScriptRoot '..\samples'
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

$p = Get-ItemProperty -Path $key -ErrorAction Stop
$layout = $p.IconLayouts
if ($layout) {
    $bin = Join-Path $outDir 'IconLayouts.bin'
    [IO.File]::WriteAllBytes($bin, $layout)
    Write-Output "IconLayouts: $($layout.Length) bytes -> $bin"
} else {
    Write-Output 'IconLayouts: <missing>'
}

$view = [ordered]@{
    FFlags          = '0x{0:X8}' -f ([uint32]$p.FFlags)
    IconSize        = $p.IconSize
    LogicalViewMode = $p.LogicalViewMode
    Mode            = $p.Mode
    GroupView       = $p.GroupView
    Sort            = if ($p.Sort) { [BitConverter]::ToString($p.Sort) } else { '<none>' }
}
$view | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $outDir 'viewstate.json') -Encoding UTF8
$view.GetEnumerator() | ForEach-Object { Write-Output ("{0,-18} {1}" -f $_.Key, $_.Value) }
