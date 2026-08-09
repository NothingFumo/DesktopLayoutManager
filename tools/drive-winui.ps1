# WinUI 3 界面驱动：切到字节编辑页并载入
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$win = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst(
    [System.Windows.Automation.TreeScope]::Children,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, 'DesktopLayoutManager - 桌面布局管理')))
if (-not $win) { Write-Output 'FAIL: 未找到窗口'; exit 1 }
Write-Output 'OK: 找到窗口'

# 找导航项"字节编辑"
$navItem = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, '字节编辑')))
if (-not $navItem) {
    # 兜底：列出可见文本
    $texts = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::Text)))
    $names = for ($i = 0; $i -lt $texts.Count; $i++) { $texts[$i].Current.Name }
    Write-Output "FAIL: 未找到导航项; 可见文本: $($names -join ' | ')"
    exit 1
}
$sel = $navItem.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
$sel.Select()
Start-Sleep -Seconds 2
Write-Output 'OK: 已切换到字节编辑页'

# 点载入按钮
$load = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, '载入当前 IconLayouts')))
if (-not $load) { Write-Output 'FAIL: 未找到载入按钮'; exit 1 }
$invoke = $load.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
$invoke.Invoke()
Start-Sleep -Seconds 3
Write-Output 'OK: 已点击载入'
Write-Output 'DONE'
