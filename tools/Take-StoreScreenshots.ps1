<#
.SYNOPSIS
  Produces Microsoft Store screenshots (1920x1080-class PNGs) from the demo data in C:\SpacefulDemo.
  Run tools\New-DemoData.ps1 first. Uses an isolated data folder; your real Spaceful data is untouched.
#>
param(
    [ValidateSet('Dark', 'Light')][string[]]$Themes = @('Dark', 'Light'),
    [string]$Exe = (Join-Path $PSScriptRoot '..\src\Spaceful.App\bin\Debug\net10.0-windows10.0.26100.0\win-x64\Spaceful.exe'),
    [string]$OutDir = (Join-Path $PSScriptRoot '..\Store screenshots'),
    [string]$Demo = 'C:\SpacefulDemo'
)

$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'UiTest.psm1') -Force -DisableNameChecking
if (-not (Test-Path $Demo)) { throw "Run tools\New-DemoData.ps1 first." }
New-Item -ItemType Directory -Force $OutDir | Out-Null

function Shot([string]$name) {
    Start-Sleep 2
    $raw = Join-Path $env:TEMP "spaceful-shot.png"
    & (Join-Path $PSScriptRoot 'Capture-Window.ps1') -OutFile $raw -ProcessName Spaceful -Maximize | Out-Null
    # A maximised window extends 8px past each screen edge; crop that border off.
    Add-Type -AssemblyName System.Drawing
    $img = [System.Drawing.Image]::FromFile($raw)
    $rect = New-Object System.Drawing.Rectangle 8, 8, ($img.Width - 16), ($img.Height - 16)
    $crop = ([System.Drawing.Bitmap]$img).Clone($rect, $img.PixelFormat)
    $crop.Save((Join-Path (Resolve-Path $OutDir) "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $crop.Dispose(); $img.Dispose(); Remove-Item $raw
    Write-Host "  saved $name.png"
}

function Scroll-Page([double]$percent) {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::IsScrollPatternAvailableProperty, $true)
    $best = (Get-Root).FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond) |
        ForEach-Object { [pscustomobject]@{ P = $_.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern) } } |
        Where-Object { $_.P.Current.VerticallyScrollable } | Sort-Object { $_.P.Current.VerticalViewSize } | Select-Object -Last 1
    if ($best) { $best.P.SetScrollPercent(-1, $percent); Start-Sleep 1 }
}

$index = 1
foreach ($theme in $Themes) {
    Write-Host "Theme: $theme" -ForegroundColor Cyan
    $data = Join-Path $env:TEMP "SpacefulScreenshotData-$theme"
    if (Test-Path $data) { cmd /c rmdir /s /q "`"$data`"" }
    New-Item -ItemType Directory $data | Out-Null
    @{ Theme = $theme; DefaultScanLocations = @($Demo); RememberWindowSize = $false; LargeFileThresholdMb = 500 } |
        ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $data 'settings.json')
    $env:SPACEFUL_DATA_DIR = $data
    $env:SPACEFUL_SCREENSHOT_MODE = '1'

    Start-Spaceful $Exe
    & (Join-Path $PSScriptRoot 'Capture-Window.ps1') -OutFile (Join-Path $env:TEMP 'warmup.png') -ProcessName Spaceful -Maximize | Out-Null

    # Unlock Premium with the Debug-only simulator so every feature is shown.
    Invoke-Named 'Settings'; Invoke-Named 'Get Premium'
    Wait-For { Test-TextPresent '^Buy in Microsoft Store$' } 5 | Out-Null
    Invoke-InDialog 'Buy in Microsoft Store'; Wait-For { Get-OpenDialog } 5 | Out-Null; Close-Dialog 'OK'

    # Walk Explore from the home folder to C:\ with history OFF, so no personal folder is ever
    # recorded in "Recent locations" (which appears in the Home screenshot).
    Invoke-Named 'Settings'; Set-Toggle 'Remember recent activity' $false
    Invoke-Named 'Explore'; Start-Sleep 1
    for ($i = 0; $i -lt 4 -and -not (Test-TextPresent '^SpacefulDemo$'); $i++) { Invoke-Named 'Up one level'; Start-Sleep 1 }
    Invoke-Named 'Settings'; Set-Toggle 'Remember recent activity' $true

    # Visit a few demo folders so Recent locations shows realistic entries, then analyse the demo.
    Invoke-Named 'Explore'; Start-Sleep 1
    Select-Row 'SpacefulDemo'; Invoke-Named 'Open'; Wait-For { Test-TextPresent '^Photos$' } 5 | Out-Null
    Select-Row 'Photos'; Invoke-Named 'Open'; Start-Sleep 1
    Invoke-Named 'Up one level'; Start-Sleep 1
    Select-Row 'Videos'; Invoke-Named 'Open'; Start-Sleep 1
    Invoke-Named 'Up one level'; Start-Sleep 1; Invoke-Named 'Up one level'; Start-Sleep 1
    Select-Row 'SpacefulDemo'; Invoke-Named 'Analyse storage'
    Wait-For { Test-TextPresent '^Total size$' } 120 | Out-Null
    Scroll-Page 10
    Shot ("{0:D2} Storage map ({1})" -f $index++, $theme)

    Invoke-Named 'Home'; Shot ("{0:D2} Home ({1})" -f $index++, $theme)

    Invoke-Named 'Duplicates'; Invoke-Named 'Find duplicates'
    Wait-For { Test-TextPresent 'could be reclaimed' } 180 | Out-Null
    Shot ("{0:D2} Duplicates ({1})" -f $index++, $theme)

    Invoke-Named 'Large files'; Invoke-Named 'Find files'
    Wait-For { Test-TextPresent ' in total$' } 120 | Out-Null
    Shot ("{0:D2} Large files ({1})" -f $index++, $theme)

    Invoke-Named 'Explore'; Start-Sleep 1
    Select-Row 'SpacefulDemo'; Invoke-Named 'Open'; Wait-For { Test-TextPresent '^Downloads$' } 5 | Out-Null
    Select-Row 'Downloads'; Invoke-Named 'Organise this folder'; Start-Sleep 1
    Invoke-Named 'Preview'; Wait-For { Test-TextPresent 'would be moved$' } 10 | Out-Null
    Shot ("{0:D2} Organise ({1})" -f $index++, $theme)

    Invoke-Named 'Explore'; Start-Sleep 1
    Select-Row 'Photos'; Invoke-Named 'Open'; Wait-For { Test-TextPresent '^Trips$' } 5 | Out-Null
    Select-Row 'Trips'; Invoke-Named 'Open'; Wait-For { Test-TextPresent '^Kyoto$' } 5 | Out-Null
    Select-Row 'Kyoto'; Invoke-Named 'Open'; Wait-For { Test-TextPresent '^Kyoto 01\.heic$' } 5 | Out-Null
    Select-Row 'Kyoto 07.heic'
    Shot ("{0:D2} Explore ({1})" -f $index++, $theme)

    Stop-Spaceful
}

Remove-Item Env:\SPACEFUL_DATA_DIR, Env:\SPACEFUL_SCREENSHOT_MODE
Write-Host "Screenshots saved to $(Resolve-Path $OutDir)" -ForegroundColor Green
