<#
.SYNOPSIS
  Development helper: drives the running Spaceful window through Windows UI Automation
  (the same API screen readers use), for smoke-testing without manual clicking.
.EXAMPLE
  powershell -File tools\Invoke-UI.ps1 -Name "Storage"
  powershell -File tools\Invoke-UI.ps1 -List
#>
param([string]$Name, [switch]$List, [int]$Index = 0, [string]$ProcessName = 'Spaceful')

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$p = Get-Process $ProcessName -ErrorAction Stop | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
$root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
$all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)

if ($List) {
    foreach ($e in $all) {
        $n = $e.Current.Name
        if ($n) { "{0,-22} {1}" -f $e.Current.ControlType.ProgrammaticName.Replace('ControlType.', ''), $n }
    }
    return
}

$matches = @($all | Where-Object { $_.Current.Name -eq $Name })
if ($matches.Count -le $Index) { throw "No element named '$Name' (found $($matches.Count))" }
$e = $matches[$Index]
foreach ($pattern in 'InvokePatternIdentifiers', 'SelectionItemPatternIdentifiers', 'TogglePatternIdentifiers', 'ExpandCollapsePatternIdentifiers') {
    $id = ("System.Windows.Automation.$pattern" -as [type])::Pattern
    $obj = $null
    if ($e.TryGetCurrentPattern($id, [ref]$obj)) {
        switch ($pattern) {
            'InvokePatternIdentifiers' { $obj.Invoke() }
            'SelectionItemPatternIdentifiers' { $obj.Select() }
            'TogglePatternIdentifiers' { $obj.Toggle() }
            'ExpandCollapsePatternIdentifiers' { $obj.Expand() }
        }
        "OK $pattern on '$Name'"
        return
    }
}
throw "Element '$Name' supports no actionable pattern"
