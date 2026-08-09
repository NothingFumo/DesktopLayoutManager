# 驱动 v2 界面：字节编辑页载入 + 校验
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

function Find-Window {
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, 'DesktopLayoutManager - 桌面布局管理')
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Children, $cond)
}

function Find-ByName($parent, $name) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, $name)
    return $parent.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Click($element) {
    $pattern = $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $pattern.Invoke()
}

$win = Find-Window
if (-not $win) { Write-Output 'FAIL: 未找到主窗口'; exit 1 }

# 切到字节编辑 Tab
$tab = Find-ByName $win 'IconLayouts 字节编辑'
if (-not $tab) { Write-Output 'FAIL: 未找到字节编辑页'; exit 1 }
$sel = $tab.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
$sel.Select()
Start-Sleep -Seconds 1

# 载入当前 IconLayouts
$load = Find-ByName $win '载入当前 IconLayouts'
if (-not $load) { Write-Output 'FAIL: 未找到载入按钮'; exit 1 }
Click $load
Start-Sleep -Seconds 2

# 校验网格行数
$grid = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::DataGrid)))
$rows = $grid.FindAll([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::DataItem)))
Write-Output "编辑器记录行数 = $($rows.Count)"
if ($rows.Count -lt 10) { Write-Output 'FAIL: 记录过少'; exit 1 }

# 取第一条记录名称
$first = $rows[0].Current.Name
Write-Output "第一条记录: $first"

# 检查状态文本
$status = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'EditorInfo')))
if ($status) { Write-Output "载入信息: $($status.Current.Name)" }
Write-Output 'DONE'
