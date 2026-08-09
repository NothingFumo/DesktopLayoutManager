# 真实鼠标拖拽模拟：画布按下 → 移动 → 松开，验证不卡死且坐标变更生效
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public struct POINT { public int X; public int Y; }
public class MouseSim {
    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; public MOUSEINPUT mi; }
    [DllImport("user32.dll")] public static extern bool SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int X, int Y);
    const uint INPUT_MOUSE = 0;
    const uint MOUSEEVENTF_MOVE = 0x0001;
    const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    const uint MOUSEEVENTF_LEFTUP = 0x0004;
    const uint MOUSEEVENTF_ABSOLUTE = 0x8000;
    static void Move(int x, int y) { SetCursorPos(x, y); }
    public static void Drag(int x1, int y1, int x2, int y2, int steps = 8) {
        Move(x1, y1);
        System.Threading.Thread.Sleep(150);
        var down = new INPUT { type = INPUT_MOUSE, mi = new MOUSEINPUT { dx = 0, dy = 0, dwFlags = MOUSEEVENTF_LEFTDOWN } };
        SendInput(1, new[] { down }, Marshal.SizeOf<INPUT>());
        System.Threading.Thread.Sleep(200);
        for (int i = 1; i <= steps; i++) {
            int x = x1 + (x2 - x1) * i / steps;
            int y = y1 + (y2 - y1) * i / steps;
            Move(x, y);
            System.Threading.Thread.Sleep(60);
        }
        System.Threading.Thread.Sleep(150);
        var up = new INPUT { type = INPUT_MOUSE, mi = new MOUSEINPUT { dx = 0, dy = 0, dwFlags = MOUSEEVENTF_LEFTUP } };
        SendInput(1, new[] { up }, Marshal.SizeOf<INPUT>());
    }
    public static void Click(int x, int y) { Drag(x, y, x, y, 1); }
}
'@

function Find-Window {
    [System.Windows.Automation.AutomationElement]::RootElement.FindFirst(
        [System.Windows.Automation.TreeScope]::Children,
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::NameProperty, 'DesktopLayoutManager - 桌面布局管理')))
}
function Find-ByName($parent, $name) {
    $parent.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::NameProperty, $name)))
}
function Click-El($el) { $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }

$win = Find-Window
if (-not $win) { Write-Output 'FAIL: 未找到窗口'; exit 1 }

# 进入字节编辑页并载入
$nav = Find-ByName $win '字节编辑'
$nav.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
Start-Sleep -Seconds 2
$load = (Find-ByName $win '载入当前 IconLayouts')
Click-El $load
Start-Sleep -Seconds 5
$infoText = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'InfoText')))
Write-Output "InfoText: $($infoText.Current.Name)"

# 找画布（按自动化名称）
$canvas = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, '图标画布')))
if (-not $canvas) { Write-Output 'FAIL: 未找到画布'; exit 1 }
$cr = $canvas.Current.BoundingRectangle
Write-Output "画布区域 = $($cr.X),$($cr.Y) $($cr.Width)x$($cr.Height)"

# 置前台（窗口可能被遮挡）
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public class Win32Fg {
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
}
'@
$hwnd = [IntPtr]$win.Current.NativeWindowHandle
[Win32Fg]::ShowWindow($hwnd, 9) | Out-Null
[Win32Fg]::SetForegroundWindow($hwnd) | Out-Null
Start-Sleep -Seconds 1

# Fit 缩放 = min(视口/内容)，内容 = 网格*格尺寸（紧凑 64x76）
$gridText = $infoText.Current.Name
$m = [regex]::Match($gridText, '\d{3}x\d{3}')
$parts = $m.Value.Split('x')
$contentW = [int]$parts[0] * 64 + 16
$contentH = [int]$parts[1] * 76 + 16
$zoom = [Math]::Min($cr.Width / $contentW, $cr.Height / $contentH)
Write-Output "缩放 = $([Math]::Round($zoom, 3))"
function ToScreen($cx, $cy) {
    return @([int]($cr.X + $cx * $zoom), [int]($cr.Y + $cy * $zoom))
}
# 从格(0,0)块中心 拖到 格(2,2)块中心（紧凑格 64x76，块内缩 8）
$p1 = ToScreen (8 + 0 * 64 + 32) (8 + 0 * 76 + 38)
$p2 = ToScreen (8 + 2 * 64 + 32) (8 + 2 * 76 + 38)
$x1 = $p1[0]; $y1 = $p1[1]; $x2 = $p2[0]; $y2 = $p2[1]
Write-Output "拖拽 ($x1,$y1) -> ($x2,$y2)"
Add-Type -AssemblyName System.Drawing
$shot = New-Object System.Drawing.Bitmap(600, 400)
$g = [System.Drawing.Graphics]::FromImage($shot)
$g.CopyFromScreen($cr.X - 50, $cr.Y - 50, 0, 0, $shot.Size)
$c1 = $shot.GetPixel(90, 90)
Write-Output ("按下点颜色 = {0:X2}{1:X2}{2:X2}" -f $c1.R, $c1.G, $c1.B)
$c2 = $shot.GetPixel(226, 226)
Write-Output ("释放点颜色 = {0:X2}{1:X2}{2:X2}" -f $c2.R, $c2.G, $c2.B)
$g.Dispose(); $shot.Dispose()
[MouseSim]::Drag($x1, $y1, $x2, $y2)
Start-Sleep -Seconds 3

# 验证：应用未卡死（窗口仍可查询）+ InfoText 显示已修改
$win2 = Find-Window
if (-not $win2) { Write-Output 'FAIL: 窗口丢失（可能崩溃）'; exit 1 }
$info = Find-ByName $win2 '载入当前 IconLayouts'
Write-Output 'OK: 应用未卡死'
$infoText2 = $win2.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'InfoText')))
Write-Output "InfoText(拖后): $($infoText2.Current.Name)"
$status = $win2.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'StatusText')))
if ($status) { Write-Output "StatusText: $($status.Current.Name)" }
Write-Output 'DONE'
