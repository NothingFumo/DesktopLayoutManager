# 驱动 DesktopLayoutManager 界面：采集 → 选中 → 恢复
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

function Find-Window {
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, 'DesktopLayoutManager - 桌面布局管理')
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Children, $cond)
}

function Find-Button($parent, $name) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, $name)
    $btn = $parent.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
    return $btn
}

function Click($element) {
    $pattern = $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $pattern.Invoke()
}

$win = Find-Window
if (-not $win) { Write-Output 'FAIL: 未找到主窗口'; exit 1 }
Write-Output "OK: 找到主窗口"

# 1. 采集并保存
$capture = Find-Button $win '采集并保存'
if (-not $capture) { Write-Output 'FAIL: 未找到采集按钮'; exit 1 }
Click $capture
Start-Sleep -Seconds 3
Write-Output 'OK: 已点击采集并保存'

# 2. 选中快照表格第一行
$grid = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::DataGrid)))
if (-not $grid) { Write-Output 'FAIL: 未找到快照表格'; exit 1 }
$rows = $grid.FindAll([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::DataItem)))
Write-Output "OK: 快照行数 = $($rows.Count)"
if ($rows.Count -lt 1) { Write-Output 'FAIL: 无快照'; exit 1 }
$sel = $rows[0].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
$sel.Select()
Start-Sleep -Seconds 1
Write-Output "OK: 已选中快照: $($rows[0].Current.Name)"

# 3. 恢复所选（会弹 MessageBox，需点掉）
$restore = Find-Button $win '恢复所选'
if (-not $restore) { Write-Output 'FAIL: 未找到恢复按钮'; exit 1 }
Click $restore
Start-Sleep -Seconds 5

# 4. 关闭可能的消息框
$msgBox = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Window)))
if ($msgBox -and $msgBox.Current.Name -ne 'DesktopLayoutManager - 桌面布局管理') {
    $ok = Find-Button $msgBox '确定'
    if ($ok) { Click $ok }
    Write-Output "OK: 已关闭消息框: $($msgBox.Current.Name)"
}

# 5. 读取状态文本
$status = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'StatusText')))
if ($status) { Write-Output "状态: $($status.Current.Name)" }
Write-Output 'DONE'
