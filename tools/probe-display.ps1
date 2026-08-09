# 核对显示器拓扑：Configuration / Connectivity / Enum\DISPLAY / Screen 信息
$ErrorActionPreference = 'SilentlyContinue'
Write-Output '=== GraphicsDrivers\Configuration ==='
Get-ChildItem 'HKLM:\SYSTEM\CurrentControlSet\Control\GraphicsDrivers\Configuration' | ForEach-Object { $_.PSChildName }
Write-Output '=== GraphicsDrivers\Connectivity ==='
Get-ChildItem 'HKLM:\SYSTEM\CurrentControlSet\Control\GraphicsDrivers\Connectivity' | ForEach-Object { $_.PSChildName }
Write-Output '=== Enum\DISPLAY ==='
Get-ChildItem 'HKLM:\SYSTEM\CurrentControlSet\Enum\DISPLAY' | ForEach-Object { $_.PSChildName }
Write-Output '=== Screen 信息 ==='
Add-Type -AssemblyName System.Windows.Forms
[System.Windows.Forms.Screen]::AllScreens | ForEach-Object {
    "{0} primary={1} bounds={2} workarea={3} dpi={4}" -f $_.DeviceName, $_.Primary, $_.Bounds, $_.WorkingArea, $_.BitsPerPixel
}
Write-Output '=== 逻辑分辨率 (GetSystemMetrics) ==='
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class SysMetrics {
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
}
'@
"SM_CXSCREEN={0} SM_CYSCREEN={1}" -f [SysMetrics]::GetSystemMetrics(0), [SysMetrics]::GetSystemMetrics(1)
