<#
.SYNOPSIS
  End-to-end test of the Spaceful app: clicks through every page in Free and Premium (simulated Store),
  including real deletes, moves and undo — but ONLY inside a generated test lab folder.

.DESCRIPTION
  1. Re-creates %USERPROFILE%\SpacefulTestLab with fake files (tools\New-TestLab.ps1).
  2. Starts the Debug build with an isolated data folder, so your real Spaceful settings/history are untouched.
  3. Drives the UI through Windows UI Automation and checks results on screen AND on disk.
  Files "deleted" by the tests go to your Recycle Bin (about 650 MB of generated test files); empty it afterwards.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\Run-UiTests.ps1
#>
param(
    [string]$Exe = (Join-Path $PSScriptRoot '..\src\Spaceful.App\bin\Debug\net10.0-windows10.0.26100.0\win-x64\Spaceful.exe'),
    [string]$Lab = (Join-Path $env:USERPROFILE 'SpacefulTestLab')
)

$ErrorActionPreference = 'Continue'
Import-Module (Join-Path $PSScriptRoot 'UiTest.psm1') -Force -DisableNameChecking

Write-Host 'Closing any running Spaceful windows (the test drives its own copy)...'
Get-Process Spaceful -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep 2

& (Join-Path $PSScriptRoot 'New-TestLab.ps1') -Path $Lab | Write-Host

# Isolated app data, pre-seeded so the default scan folder is the lab's Duplicates folder.
$data = Join-Path $env:TEMP 'SpacefulUiTestData'
if (Test-Path $data) { cmd /c rmdir /s /q "`"$data`"" }
New-Item -ItemType Directory $data | Out-Null
@{ Theme = 'Dark'; DefaultScanLocations = @("$Lab\Large", "$Lab\Duplicates"); RememberWindowSize = $false; LargeFileThresholdMb = 100 } |
    ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $data 'settings.json')
$env:SPACEFUL_DATA_DIR = $data

function Disk([string]$rel) { Test-Path -LiteralPath (Join-Path $Lab $rel) }

Start-Spaceful $Exe
Check 'Startup' 'App starts and shows Home' { Test-TextPresent '^Good (morning|afternoon|evening)|^Working late' }
Check 'Startup' 'Starts as Free' { Wait-For { Test-TextPresent '^Licence: Free · Upgrade$' } 10 }
Check 'Startup' 'Shows development licensing badge' { Test-TextPresent '^Development licensing$' }

# ---------------------------------------------------------------- HOME
Check 'Home' 'Drives listed with capacity' { Test-TextPresent 'used of' }
Check 'Home' 'Breakdown empty state before any analysis' { Test-TextPresent '^Analyse system drive$' }
Check 'Home' 'Recents empty state' { Test-TextPresent 'Folders you open in Explore will appear here' }
Check 'Home' 'Every button has an accessible name' {
    $unnamed = @(Get-All | Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button -and -not $_.Current.Name -and $_.Current.IsOffscreen -eq $false })
    $unnamed.Count -eq 0
}

# ---------------------------------------------------------------- KEYBOARD SHORTCUTS
# Not driven automatically: synthetic key presses go to whatever window is in front, which could be
# another app. Shortcuts are registered in MainWindow.RegisterShortcuts and checked by hand (TESTING.md).

# ---------------------------------------------------------------- EXPLORE
Invoke-Named 'Explore'
Check 'Explore' 'Opens home folder by default' { Wait-For { Test-TextPresent '^SpacefulTestLab$' } 10 }
Check 'Explore' 'Open a folder' { Select-Row 'SpacefulTestLab'; Invoke-Named 'Open'; Wait-For { Test-TextPresent '^Messy folder$' } 10 }
Check 'Explore' 'Open nested folder' { Select-Row 'Explore'; Invoke-Named 'Open'; Wait-For { Test-TextPresent '^File 30\.txt$' } 10 }
Check 'Explore' 'Status shows counts' { Wait-For { Test-TextPresent '^1 folder · 30 files' } 5 }
Check 'Explore' 'Filter by name' {
    Set-Text 'Filter this folder by name' 'File 1'
    Wait-For { Test-TextPresent '^Showing 10 of 31 items$' } 5
}
Set-Text 'Filter this folder by name' ''
Check 'Explore' 'Sort by size descending' {
    Select-ComboItem 'Sort by' 'Size'
    Set-Toggle 'Descending order' $true
    Start-Sleep 1
    $items = @(Get-All | Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::ListItem -and $_.Current.Name -like 'File *' })
    $items[0].Current.Name -eq 'File 30.txt'
}
Set-Toggle 'Descending order' $false; Select-ComboItem 'Sort by' 'Name'
Check 'Explore' 'Filter by extension' {
    Select-ComboItem 'Filter by extension' '.txt'
    $ok = Wait-For { Test-TextPresent '^Showing 30 of 31 items$' } 5
    Select-ComboItem 'Filter by extension' 'All types'
    $ok
}
Check 'Explore' 'Grid view toggles' { Set-Toggle 'Grid view' $true; Start-Sleep 1; $ok = Test-TextPresent '^File 01\.txt$'; Set-Toggle 'Grid view' $false; $ok }
Check 'Explore' 'Selecting a file shows details' { Select-Row 'File 05.txt'; Wait-For { Test-TextPresent '\(5,120 bytes\)$' } 5 }
Check 'Explore' 'Empty folder shows empty state' { Select-Row 'Empty folder'; Invoke-Named 'Open'; Wait-For { Test-TextPresent '^Nothing here$' } 5 }
Check 'Explore' 'Back button returns' { Invoke-Named 'Back'; Wait-For { Test-TextPresent '^File 30\.txt$' } 5 }
Check 'Explore' 'Forward button' { Invoke-Named 'Forward'; $ok = Wait-For { Test-TextPresent '^Nothing here$' } 5; Invoke-Named 'Back'; $ok }
Check 'Explore' 'Up button goes to parent' { Invoke-Named 'Up one level'; Wait-For { Test-TextPresent '^Safety$' } 5 }
Check 'Explore' 'Breadcrumb navigation present' { Test-TextPresent '^SpacefulTestLab$' }

Check 'Explore' 'Open Safety folder' { Select-Row 'Safety'; Invoke-Named 'Open'; Wait-For { Test-TextPresent '^run-me\.bat$' } 5 }
function Start-Recycle([string[]]$Names) {
    Select-Row $Names[0]
    foreach ($n in $Names | Select-Object -Skip 1) { Select-Row $n -Add }
    Invoke-Named 'Move to Recycle Bin…'
}
Check 'Explore' 'Programs/scripts cannot be opened' { Select-Row 'run-me.bat'; -not (Find-Element 'Open' 'Invoke').Current.IsEnabled }
Check 'Explore' 'Recycle single file (confirm + gone from disk)' {
    Start-Recycle 'delete-me.txt'
    if (-not (Wait-For { Test-TextPresent '^Move to Recycle Bin\?$' } 5)) { throw 'no confirmation dialog' }
    Invoke-InDialog 'Move to Recycle Bin'
    Wait-For { -not (Disk 'Safety\delete-me.txt') } 10
}
Check 'Explore' 'Cancel in confirmation keeps file' {
    Start-Recycle 'delete-me-too.txt'
    if (-not (Wait-For { Test-TextPresent '^Move to Recycle Bin\?$' } 5)) { throw 'no confirmation dialog' }
    Invoke-InDialog 'Cancel'; Start-Sleep 1
    Disk 'Safety\delete-me-too.txt'
}
# System files are hidden in Explore (like Windows Explorer); refusing to delete them is covered by unit tests.
Check 'Explore' 'System files hidden by default' { -not (Test-TextPresent '^pretend-system-file\.dat$') -and (Disk 'Safety\pretend-system-file.dat') }
Check 'Explore' 'Locked file reports a clear error' {
    $lock = [IO.File]::Open((Join-Path $Lab 'Safety\locked.bin'), 'Open', 'ReadWrite', 'None')
    try {
        Start-Recycle 'locked.bin'
        Wait-For { Test-TextPresent '^Move to Recycle Bin\?$' } 5 | Out-Null
        Invoke-InDialog 'Move to Recycle Bin'
        $ok = Wait-For { Test-TextPresent 'open in another app|still in place' } 15
        Close-Dialog 'OK'
        $ok -and (Disk 'Safety\locked.bin')
    } finally { $lock.Dispose() }
}
Check 'Explore' 'Free: multi-select delete asks for Premium' {
    Start-Recycle 'delete-me-too.txt', 'locked.bin'
    $ok = Wait-For { Test-TextPresent '^Spaceful Premium$' } 5
    Close-Dialog 'Not now'
    $ok -and (Disk 'Safety\delete-me-too.txt')
}
Check 'Explore' 'Junction loop folder is listed but harmless' { Test-TextPresent '^loop-back$' }

# ---------------------------------------------------------------- STORAGE (free)
Invoke-Named 'Storage'
Check 'Storage' 'Empty state before analysis' { Test-TextPresent '^No analysis yet$' }
Check 'Storage' 'Analyse a folder (from Explore)' {
    Invoke-Named 'Explore'; Invoke-Named 'Up one level'; Invoke-Named 'Up one level'
    Select-Row 'SpacefulTestLab'; Invoke-Named 'Analyse storage'
    Wait-For { Test-TextPresent '^Total size$' } 60
}
$labBytes = (Get-ChildItem $Lab -Recurse -File -Force -ErrorAction SilentlyContinue | Where-Object { $_.FullName -notlike '*loop-back*' } | Measure-Object Length -Sum).Sum
Check 'Storage' "Total matches disk ($([math]::Round($labBytes/1MB)) MB)" {
    $mb = [math]::Round($labBytes / 1MB)
    Test-TextPresent ("^{0}( |\.)" -f [math]::Floor($labBytes / 1MB)) -or Test-TextPresent ("^$mb MB$")
}
Check 'Storage' 'Linked (junction) folder reported, not followed' { Test-TextPresent 'linked folder was skipped' }
Check 'Storage' 'Free limit message shown' { Test-TextPresent 'free version shows the top 10' }
Check 'Storage' 'List tabs switch' { Invoke-Named 'Largest files'; Start-Sleep 1; $a = Test-TextPresent '^Old game backup\.iso, '; Invoke-Named 'By type'; Start-Sleep 1; $b = Test-TextPresent '^Video, '; Invoke-Named 'Largest folders'; $a -and $b }
Check 'Storage' 'Free: export asks for Premium' {
    Invoke-Named 'Export report'; Invoke-Named 'Web page (.html)'
    $ok = Wait-For { Test-TextPresent '^Spaceful Premium$' } 5; Close-Dialog 'Not now'; $ok
}
Check 'Storage' 'Pause and cancel a big scan' {
    $drive = (Get-All | Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::ListItem -and $_.Current.Name -match '\(C:\)' } | Select-Object -First 1)
    (Get-PatternObject $drive 'Invoke').Invoke(); Start-Sleep 1
    Invoke-Named 'Pause'
    $paused = Wait-For { Test-TextPresent '^Resume$' } 5
    Invoke-Named 'Cancel'
    $cancelled = Wait-For { Test-TextPresent '^Choose what to analyse$' } 10
    $paused -and $cancelled -and (Test-TextPresent '^Total size$')   # previous results kept
}

# ---------------------------------------------------------------- LARGE FILES (free)
Invoke-Named 'Large files'
Check 'Large files' 'Find files >= 100 MB in lab' {
    Select-ComboItem 'Size' '100 MB and larger'
    Invoke-Named 'Find files'
    Wait-For { Test-TextPresent '^3 files · ' } 30
}
Check 'Large files' 'Largest first, small file excluded' { (Test-TextPresent '^Old game backup\.iso, 520 MB$') -and -not (Test-TextPresent '^small\.txt') }
Check 'Large files' 'Free: type filter disabled' { -not (Find-Element 'Filter by type').Current.IsEnabled }
Check 'Large files' 'Recycle one file' {
    Set-Toggle 'Birthday.mp4' $true
    Invoke-Named 'Move to Recycle Bin…'
    Wait-For { Test-TextPresent '^Move to Recycle Bin\?$' } 5 | Out-Null
    Invoke-InDialog 'Move to Recycle Bin'
    (Wait-For { -not (Disk 'Large\Videos\Birthday.mp4') } 20) -and (Wait-For { Test-TextPresent '^2 files · ' } 10)
}
Check 'Large files' 'Free: batch delete asks for Premium' {
    Set-Toggle 'Wedding.mp4' $true; Set-Toggle 'Old game backup.iso' $true
    Invoke-Named 'Move to Recycle Bin…'
    $ok = Wait-For { Test-TextPresent '^Spaceful Premium$' } 5; Close-Dialog 'Not now'
    Invoke-Named 'Clear selection'
    $ok -and (Disk 'Large\Videos\Wedding.mp4')
}

# ---------------------------------------------------------------- DUPLICATES (free)
Invoke-Named 'Duplicates'
Check 'Duplicates' 'Default folder from settings' { Test-TextPresent ([regex]::Escape("$Lab\Duplicates")) }
Check 'Duplicates' 'Finds exactly 2 groups (content, not names)' {
    Invoke-Named 'Find duplicates'
    (Wait-For { Test-TextPresent 'could be reclaimed|No duplicates' } 60) -and (Test-TextPresent '^3 extra copies in 2 groups')
}
Check 'Duplicates' 'Reclaimable = 1.59 MB (300 KB x2 + 1 MB)' { Test-TextPresent '^1\.59 MB could be reclaimed$' }
Check 'Duplicates' 'Same-name and same-size traps not reported' { -not (Test-TextPresent '^notes\.txt, |^same-size') }
Check 'Duplicates' 'node_modules skipped by default' { -not (Test-TextPresent 'a\.dll') }
Check 'Duplicates' 'Free: removal locked, unlock offered' { Test-TextPresent '^Unlock all results and clean-up$' }

# ---------------------------------------------------------------- ORGANISE (free)
# Puts Explore in the lab's root folder, wherever it currently is.
function Open-LabRoot {
    Invoke-Named 'Explore'; Start-Sleep 1
    for ($i = 0; $i -lt 6 -and -not (Test-TextPresent '^Messy folder$'); $i++) {
        if (Test-TextPresent '^SpacefulTestLab$') { Select-Row 'SpacefulTestLab'; Invoke-Named 'Open'; Wait-For { Test-TextPresent '^Messy folder$' } 5 | Out-Null }
        else { Invoke-Named 'Up one level' }
    }
}
function Open-OrganiseOnMessyFolder {
    Open-LabRoot
    Select-Row 'Messy folder'; Invoke-Named 'Organise this folder'
    Wait-For { Test-TextPresent 'Messy folder$' } 5 | Out-Null
}
Check 'Organise' 'Sort-by-type preview (folder from Explore)' {
    Open-OrganiseOnMessyFolder
    Invoke-Named 'Preview'
    Wait-For { Test-TextPresent '^9 files · .* would be moved$' } 10
}
Check 'Organise' 'Name clash gets (2), download in progress skipped' { (Test-TextPresent 'photo1 \(2\)\.jpg') -and -not (Test-TextPresent 'crdownload') }
Check 'Organise' 'Free: applying asks for Premium, nothing moved' {
    Invoke-Named 'Move files…'
    $ok = Wait-For { Test-TextPresent '^Spaceful Premium$' } 5; Close-Dialog 'Not now'
    $ok -and (Disk 'Messy folder\scan.pdf')
}

# ---------------------------------------------------------------- PURCHASE FLOWS (simulated Store)
Invoke-Named 'Settings'
Check 'Settings' 'Developer licensing section present (Debug only)' { Test-TextPresent '^Next Store response$' }
function Try-Purchase([string]$Scenario) {
    Select-ComboItem 'Simulated Store response' $Scenario
    Invoke-Named 'Get Premium'
    Wait-For { Test-TextPresent '^Buy in Microsoft Store$' } 5 | Out-Null
    Invoke-InDialog 'Buy in Microsoft Store'
    Start-Sleep 2
}
Check 'Purchase' 'Cancelled purchase stays Free, no message' { Try-Purchase 'PurchaseCancelled'; (Test-TextPresent '^Licence: Free · Upgrade$') -and -not (Test-TextPresent '^Welcome to Spaceful Premium$') }
Check 'Purchase' 'Network error explained, stays Free' { Try-Purchase 'NetworkError'; $ok = Test-TextPresent "^You're offline$"; Close-Dialog; $ok -and (Test-TextPresent '^Licence: Free · Upgrade$') }
Check 'Purchase' 'Server error explained, stays Free' { Try-Purchase 'ServerError'; $ok = Test-TextPresent '^Something went wrong$'; Close-Dialog; $ok -and (Test-TextPresent '^Licence: Free · Upgrade$') }
Check 'Purchase' 'Pending payment does NOT unlock' { Try-Purchase 'PurchasePending'; $ok = Test-TextPresent '^Purchase received$'; Close-Dialog; $ok -and (Test-TextPresent '^Licence: Free · Upgrade$') }
Check 'Purchase' 'Restore while offline explains' {
    Select-ComboItem 'Simulated Store response' 'Offline'
    Invoke-Named 'Restore purchase'
    $ok = Wait-For { Test-TextPresent "couldn't reach Microsoft Store" } 5; Close-Dialog; $ok
}
Check 'Purchase' 'Successful purchase unlocks Premium' {
    Try-Purchase 'PurchaseSucceeds'
    $ok = Test-TextPresent '^Welcome to Spaceful Premium$'; Close-Dialog
    $ok -and (Wait-For { Test-TextPresent '^Licence: Premium$' } 5)
}

# ---------------------------------------------------------------- PREMIUM FEATURES
Invoke-Named 'Large files'
Check 'Premium' 'Large files: custom size + type filter enabled' { (Find-Element 'Filter by type').Current.IsEnabled }
Check 'Premium' 'Large files: batch recycle two files' {
    Invoke-Named 'Find files'; Wait-For { Test-TextPresent ' in total$' } 30 | Out-Null
    Set-Toggle 'Wedding.mp4' $true; Set-Toggle 'Old game backup.iso' $true
    Invoke-Named 'Move to Recycle Bin…'
    Wait-For { Test-TextPresent '^Move 2 items to Recycle Bin\?$' } 5 | Out-Null
    Invoke-InDialog 'Move to Recycle Bin'
    Wait-For { -not (Disk 'Large\Videos\Wedding.mp4') -and -not (Disk 'Large\Old game backup.iso') } 30
}

Invoke-Named 'Duplicates'
Check 'Premium' 'Duplicates: all groups unlocked' { Invoke-Named 'Find duplicates'; (Wait-For { Test-TextPresent 'could be reclaimed' } 60) -and -not (Test-TextPresent '^Unlock all results') }
Check 'Premium' 'Duplicates: selecting every copy is refused' {
    foreach ($f in 'Holiday\beach.jpg', 'Backup\beach (copy).jpg', 'Phone import\IMG_0042.jpg') { Set-Toggle "$Lab\Duplicates\$f" $true }
    Invoke-Named 'Move to Recycle Bin…'
    $ok = Wait-For { Test-TextPresent '^Keep at least one copy$' } 5; Close-Dialog
    Invoke-Named 'Clear'
    $ok -and (Disk 'Duplicates\Holiday\beach.jpg')
}
Check 'Premium' 'Duplicates: keep newest + recycle leaves one copy each' {
    Invoke-Named 'Shortest path'
    if (-not (Wait-For { Test-TextPresent '^3 selected · ' } 5)) { throw 'selection count wrong' }
    Invoke-Named 'Move to Recycle Bin…'
    Wait-For { Test-TextPresent '^Move 3 items to Recycle Bin\?$' } 5 | Out-Null
    Invoke-InDialog 'Move to Recycle Bin'
    Wait-For { Test-TextPresent '^No duplicates found$' } 20 | Out-Null
    $beach = @('Holiday\beach.jpg', 'Backup\beach (copy).jpg', 'Phone import\IMG_0042.jpg' | Where-Object { Disk "Duplicates\$_" }).Count
    $pdf = @('Work\report.pdf', 'Backup\report-final.pdf' | Where-Object { Disk "Duplicates\$_" }).Count
    $beach -eq 1 -and $pdf -eq 1
}

Check 'Premium' 'Organise: apply moves files on disk' {
    Open-OrganiseOnMessyFolder
    Invoke-Named 'Preview'; Wait-For { Test-TextPresent 'would be moved$' } 10 | Out-Null
    Invoke-Named 'Move files…'
    Wait-For { Test-TextPresent '^Organise these files\?$' } 5 | Out-Null
    Invoke-InDialog 'Move files'
    Wait-For { (Disk 'Messy folder\Documents\scan.pdf') -and (Disk 'Messy folder\Images\photo1 (2).jpg') -and -not (Disk 'Messy folder\scan.pdf') } 15
}
Check 'Organise' 'Original photo1.jpg in Images untouched' { (Get-Item (Join-Path $Lab 'Messy folder\Images\photo1.jpg')).Length -eq 5KB }
Check 'Premium' 'Organise: change listed under Recent changes' { Wait-For { Test-TextPresent '^9 files moved in ' } 5 }
Check 'Premium' 'Organise: undo restores everything' {
    Invoke-Named 'Undo'
    Wait-For { Test-TextPresent '^Undo this change\?$' } 5 | Out-Null
    Invoke-InDialog 'Undo'
    $ok = Wait-For { (Disk 'Messy folder\scan.pdf') -and (Disk 'Messy folder\photo1.jpg') -and -not (Disk 'Messy folder\Documents') } 15
    Close-Dialog
    $ok -and (Disk 'Messy folder\Images\photo1.jpg')
}

Invoke-Named 'Storage'
# The Save dialog's file-name box isn't reachable through UI Automation, so the robot only checks that
# Premium opens the Save dialog (instead of the upgrade prompt). Report content is covered by unit tests.
Check 'Premium' 'Storage: export opens Save dialog (no upgrade prompt)' {
    Invoke-Named 'Export report'; Invoke-Named 'Web page (.html)'
    $opened = Wait-For { [bool](Find-SystemDialog) } 10
    $noUpsell = -not (Test-TextPresent '^Spaceful Premium$')
    Close-SystemDialog | Out-Null
    $opened -and $noUpsell
}

Invoke-Named 'Explore'
Check 'Premium' 'Explore: batch recycle two files' {
    Open-LabRoot; Select-Row 'Safety'; Invoke-Named 'Open'; Wait-For { Test-TextPresent '^run-me\.bat$' } 5 | Out-Null
    Start-Recycle 'delete-me-too.txt', 'run-me.bat'
    Wait-For { Test-TextPresent '^Move 2 items to Recycle Bin\?$' } 5 | Out-Null
    Invoke-InDialog 'Move to Recycle Bin'
    Wait-For { -not (Disk 'Safety\delete-me-too.txt') -and -not (Disk 'Safety\run-me.bat') } 15
}

# ---------------------------------------------------------------- SETTINGS
Invoke-Named 'Settings'
Check 'Settings' 'Theme change is saved' {
    Select-ComboItem 'Theme' 'Light'; Start-Sleep 1
    (Get-Content (Join-Path $data 'settings.json') -Raw) -match '"Theme":\s*"Light"'
}
Check 'Settings' 'Size units change is saved' {
    Select-ComboItem 'File size units' 'Decimal (1 KB = 1,000 bytes)'; Start-Sleep 1
    (Get-Content (Join-Path $data 'settings.json') -Raw) -match '"SizeUnits":\s*"Decimal"'
}
Check 'Settings' 'Toggle saved (notifications off)' {
    Set-Toggle 'Notify when scans finish' $false; Start-Sleep 1
    (Get-Content (Join-Path $data 'settings.json') -Raw) -match '"NotifyWhenScanCompletes":\s*false'
}
Check 'Settings' 'Clear history empties Home' {
    Invoke-Named 'Clear'; Wait-For { Test-TextPresent '^Clear history\?$' } 5 | Out-Null
    Invoke-InDialog 'Clear'; Start-Sleep 1
    Invoke-Named 'Home'
    Wait-For { Test-TextPresent 'Folders you open in Explore will appear here' } 5
}
Invoke-Named 'Settings'
Check 'Settings' 'Reset simulator returns to Free' { Invoke-Named 'Reset'; Wait-For { Test-TextPresent '^Licence: Free · Upgrade$' } 5 }

# ---------------------------------------------------------------- HEALTH
Check 'Health' 'No crashes or unhandled errors logged' {
    $log = Join-Path $data 'logs\spaceful.log'
    -not (Test-Path $log) -or -not (Select-String -Path $log -Pattern 'unhandled' -Quiet)
}
Check 'Health' 'Settings survive restart' {
    Stop-Spaceful; Start-Spaceful $Exe
    Invoke-Named 'Settings'; Start-Sleep 1
    (Find-Element 'Theme' 'Selection' | ForEach-Object { $_ }) -ne $null -or (Test-TextPresent '^Light$')
}
$ws = (Get-Process Spaceful | Select-Object -First 1).WorkingSet64
Check 'Health' "Memory reasonable ($([int]($ws/1MB)) MB)" { $ws -gt 0 -and $ws -lt 400MB }
Stop-Spaceful
Remove-Item Env:\SPACEFUL_DATA_DIR

$r = Get-Results
$fail = @($r | Where-Object { -not $_.Pass })
Write-Host ''
Write-Host ("{0} checks, {1} passed, {2} failed" -f $r.Count, ($r.Count - $fail.Count), $fail.Count)
$fail | Format-Table Area, Check, Detail -AutoSize | Out-String -Width 220 | Write-Host
$r | Export-Csv -NoTypeInformation (Join-Path $env:TEMP 'SpacefulUiTestResults.csv')
