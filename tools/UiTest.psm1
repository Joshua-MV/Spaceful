# UI Automation helpers for Spaceful end-to-end tests. Uses the same API as screen readers,
# so anything these helpers can't reach is also a likely accessibility gap.

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms
$script:A = [System.Windows.Automation.AutomationElement]
$script:Tree = [System.Windows.Automation.TreeScope]
$script:Results = New-Object System.Collections.Generic.List[object]
$script:Proc = $null

Add-Type @"
using System; using System.Runtime.InteropServices;
public static class UiWin {
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
}
"@

function Start-Spaceful([string]$Exe) {
    Get-Process Spaceful -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 500
    $script:Proc = Start-Process $Exe -PassThru
    for ($i = 0; $i -lt 40 -and $script:Proc.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 250; $script:Proc.Refresh() }
    Start-Sleep 2
}

function Stop-Spaceful { if ($script:Proc -and -not $script:Proc.HasExited) { $script:Proc.CloseMainWindow() | Out-Null; Start-Sleep 2; if (-not $script:Proc.HasExited) { $script:Proc.Kill() } } }

function Test-Alive { $script:Proc.Refresh(); -not $script:Proc.HasExited }

function Get-Root { $script:Proc.Refresh(); $script:A::FromHandle($script:Proc.MainWindowHandle) }

function Get-All([System.Windows.Automation.AutomationElement]$Root = (Get-Root)) {
    # UI Automation occasionally fails mid-layout; retry briefly.
    for ($i = 0; $i -lt 4; $i++) {
        try { return $Root.FindAll($script:Tree::Descendants, [System.Windows.Automation.Condition]::TrueCondition) }
        catch { Start-Sleep -Milliseconds 400; $Root = Get-Root }
    }
    $Root.FindAll($script:Tree::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
}

function Get-Names { (Get-All) | ForEach-Object { $_.Current.Name } | Where-Object { $_ } }

function Test-TextPresent([string]$Pattern) { [bool]((Get-Names) | Where-Object { $_ -match $Pattern } | Select-Object -First 1) }

function Get-PatternObject($e, [string]$Kind) {
    $id = ("System.Windows.Automation.$($Kind)PatternIdentifiers" -as [type])::Pattern
    $o = $null
    if ($e.TryGetCurrentPattern($id, [ref]$o)) { return $o }
    $null
}

function Find-Element([string]$Name, [string]$Kind = $null, [int]$Index = 0, [switch]$Regex) {
    $all = @(Get-All | Where-Object { if ($Regex) { $_.Current.Name -match $Name } else { $_.Current.Name -eq $Name } })
    if ($Kind) { $all = @($all | Where-Object { Get-PatternObject $_ $Kind }) }
    if ($all.Count -le $Index) { return $null }
    $all[$Index]
}

# Clicks/activates the first element with this name that supports an action.
function Invoke-Named([string]$Name, [int]$Index = 0, [switch]$Regex) {
    $all = @(Get-All | Where-Object { if ($Regex) { $_.Current.Name -match $Name } else { $_.Current.Name -eq $Name } })
    $actionable = @()
    foreach ($e in $all) { foreach ($k in 'Invoke', 'SelectionItem', 'Toggle', 'ExpandCollapse') { if (Get-PatternObject $e $k) { $actionable += , @($e, $k); break } } }
    if ($actionable.Count -le $Index) { throw "No actionable element named '$Name'" }
    $e, $k = $actionable[$Index]
    $p = Get-PatternObject $e $k
    switch ($k) { 'Invoke' { $p.Invoke() } 'SelectionItem' { $p.Select() } 'Toggle' { $p.Toggle() } 'ExpandCollapse' { $p.Expand() } }
    Start-Sleep -Milliseconds 600
}

function Set-Toggle([string]$Name, [bool]$On, [int]$Index = 0) {
    $e = Find-Element $Name 'Toggle' $Index
    if (-not $e) { throw "No toggle '$Name'" }
    $p = Get-PatternObject $e 'Toggle'
    $state = $p.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On
    if ($state -ne $On) { $p.Toggle(); Start-Sleep -Milliseconds 300 }
}

function Select-ComboItem([string]$ComboName, [string]$Item, [int]$Index = 0) {
    $combo = Find-Element $ComboName 'ExpandCollapse' $Index
    if (-not $combo) { throw "No combo '$ComboName'" }
    (Get-PatternObject $combo 'ExpandCollapse').Expand(); Start-Sleep -Milliseconds 500
    Invoke-Named $Item
}

function Set-Text([string]$Name, [string]$Value, [int]$Index = 0) {
    $e = Find-Element $Name 'Value' $Index
    if (-not $e) { throw "No text box '$Name'" }
    (Get-PatternObject $e 'Value').SetValue($Value); Start-Sleep -Milliseconds 400
}

# Selects a list row by its accessible name (content rows come after navigation items, so the last match wins).
function Select-Row([string]$Name, [switch]$Add) {
    $rows = @(Get-All | Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::ListItem -and $_.Current.Name -eq $Name })
    if ($rows.Count -eq 0) { throw "No row " }
    $p = Get-PatternObject $rows[-1] SelectionItem
    if ($Add) { $p.AddToSelection() } else { $p.Select() }
    Start-Sleep -Milliseconds 500
}

function Wait-For([scriptblock]$Condition, [int]$TimeoutSeconds = 60) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        try { if (& $Condition) { return $true } } catch {}
        Start-Sleep -Milliseconds 500
    }
    $false
}

# Windows file dialogs show up either as a child of Spaceful's window or as a top-level window.
function Find-SystemDialog {
    $children = (Get-Root).FindAll($script:Tree::Children, [System.Windows.Automation.Condition]::TrueCondition)
    $tops = $script:A::RootElement.FindAll($script:Tree::Children, [System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.ProcessId -eq $script:Proc.Id }
    @($children) + @($tops) | Where-Object { $_.Current.ClassName -eq '#32770' } | Select-Object -First 1
}

# Drives the Windows "Select folder" dialog opened by the app.
function Complete-FolderPicker([string]$Folder) {
    $dlg = $null
    for ($i = 0; $i -lt 20 -and -not $dlg; $i++) {
        Start-Sleep -Milliseconds 500
        $dlg = Find-SystemDialog
    }
    if (-not $dlg) { throw 'Folder picker did not open' }
    $edits = $dlg.FindAll($script:Tree::Descendants, (New-Object System.Windows.Automation.PropertyCondition($script:A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit)))
    $folderBox = $edits | Where-Object { $_.Current.Name -match 'Folder' } | Select-Object -First 1
    if (-not $folderBox) { $folderBox = $edits | Select-Object -Last 1 }
    (Get-PatternObject $folderBox 'Value').SetValue($Folder)
    Start-Sleep -Milliseconds 300
    $btn = $dlg.FindAll($script:Tree::Descendants, (New-Object System.Windows.Automation.PropertyCondition($script:A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))) |
        Where-Object { $_.Current.Name -eq 'Select Folder' } | Select-Object -First 1
    (Get-PatternObject $btn 'Invoke').Invoke()
    Start-Sleep 1
}

# Drives the Windows "Save as" dialog opened by the app.
function Complete-SavePicker([string]$File) {
    $dlg = $null
    for ($i = 0; $i -lt 20 -and -not $dlg; $i++) {
        Start-Sleep -Milliseconds 500
        $dlg = Find-SystemDialog
    }
    if (-not $dlg) { throw 'Save dialog did not open' }
    $edit = $dlg.FindAll($script:Tree::Descendants, (New-Object System.Windows.Automation.PropertyCondition($script:A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit))) |
        Where-Object { $_.Current.Name -match 'File name' } | Select-Object -First 1
    (Get-PatternObject $edit 'Value').SetValue($File)
    Start-Sleep -Milliseconds 300
    $btn = $dlg.FindAll($script:Tree::Descendants, (New-Object System.Windows.Automation.PropertyCondition($script:A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button))) |
        Where-Object { $_.Current.Name -eq 'Save' } | Select-Object -First 1
    (Get-PatternObject $btn 'Invoke').Invoke()
    Start-Sleep 1
}

# The open in-app dialog (WinUI ContentDialogs appear as a "Popup" window titled with the dialog title).
function Get-OpenDialog {
    @(Get-All | Where-Object { $_.Current.ClassName -eq 'Popup' -and $_.Current.Name -and $_.Current.Name -ne 'Popup' }) | Select-Object -Last 1
}

# Clicks a button inside the open dialog only (pages often have a button with the same name).
function Invoke-InDialog([string]$Button) {
    $dlg = Get-OpenDialog
    if (-not $dlg) { throw "No dialog open (wanted '$Button')" }
    $btn = $dlg.FindAll($script:Tree::Descendants, [System.Windows.Automation.Condition]::TrueCondition) |
        Where-Object { $_.Current.Name -eq $Button -and (Get-PatternObject $_ 'Invoke') } | Select-Object -First 1
    if (-not $btn) { throw "Dialog '$($dlg.Current.Name)' has no button '$Button'" }
    (Get-PatternObject $btn 'Invoke').Invoke(); Start-Sleep -Milliseconds 700
}

function Close-Dialog([string]$Button = 'OK') { if (Get-OpenDialog) { Invoke-InDialog $Button } }

# Closes a Windows file dialog with WM_CLOSE (targets that window only; no keyboard input).
function Close-SystemDialog {
    $d = Find-SystemDialog
    if ($d) { [UiWin]::PostMessage([IntPtr]$d.Current.NativeWindowHandle, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null; Start-Sleep 1; return $true }
    $false
}

function Check([string]$Area, [string]$Name, [scriptblock]$Test) {
    $ok = $false; $detail = ''
    try { $r = & $Test; $ok = [bool]$r; if (-not $ok) { $detail = 'condition false' } } catch { $detail = $_.Exception.Message }
    if (-not (Test-Alive)) { $ok = $false; $detail = 'APP CRASHED ' + $detail }
    $script:Results.Add([pscustomobject]@{ Area = $Area; Check = $Name; Pass = $ok; Detail = $detail })
    $mark = if ($ok) { 'PASS' } else { 'FAIL' }
    Write-Host ("[{0}] {1,-14} {2} {3}" -f $mark, $Area, $Name, $detail)
}

function Get-Results { $script:Results }

Export-ModuleMember -Function *
