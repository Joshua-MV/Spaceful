<#
.SYNOPSIS
  One command to produce the files you upload to Microsoft Partner Center.

.DESCRIPTION
  1. Runs all automated tests (stops if any fail).
  2. Builds and verifies the x64 package and the ARM64 package (stops on any failure).
  3. Copies the two .msixupload files into "Upload to Partner Center\" in the project folder.

  Run tools\Set-StoreIdentity.ps1 first (once), with your Partner Center values.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\Build-StorePackage.ps1
#>
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$env:PATH = "$env:LOCALAPPDATA\Microsoft\dotnet;$env:PATH"
Push-Location $root
try {
    Get-Process Spaceful -ErrorAction SilentlyContinue | Stop-Process -Force
    if (Test-Path artifacts) { Remove-Item artifacts -Recurse -Force }
    # Always build from scratch: MSIX staging folders (bin\<platform>\Release\…\Upload) can keep an
    # old AppxManifest.xml, which once put a stale identity into a package.
    foreach ($dir in 'src\Spaceful.App\bin', 'src\Spaceful.App\obj', 'src\Spaceful.Core\bin', 'src\Spaceful.Core\obj') {
        if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
    }

    Write-Host 'Step 1/3  Running automated tests...' -ForegroundColor Cyan
    dotnet build tests/Spaceful.Core.Tests -c Debug -v q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Test project failed to build.' }
    $testOutput = dotnet exec tests/Spaceful.Core.Tests/bin/Debug/net10.0-windows/Spaceful.Core.Tests.dll 2>&1
    $summary = $testOutput | Select-String 'Total:' | Select-Object -Last 1
    Write-Host "          $($summary.Line.Trim())"
    if ($LASTEXITCODE -ne 0 -or $summary.Line -notmatch 'Failed: 0') { throw 'Tests failed - fix before publishing.' }

    $outDir = Join-Path $root 'Upload to Partner Center'
    if (Test-Path $outDir) { Remove-Item $outDir -Recurse -Force }
    New-Item -ItemType Directory $outDir | Out-Null

    $step = 2
    foreach ($platform in 'x64', 'ARM64') {
        Write-Host "Step $step/3  Building and checking $platform package..." -ForegroundColor Cyan
        & (Join-Path $PSScriptRoot 'Verify-Release.ps1') -Platform $platform
        if ($LASTEXITCODE -ne 0) { throw "$platform package failed its checks." }
        Get-ChildItem artifacts\AppPackages -Filter "*_$($platform.ToLowerInvariant()).msixupload" | Copy-Item -Destination $outDir
        Get-ChildItem artifacts\AppPackages -Filter "*_$platform.msixupload" | Copy-Item -Destination $outDir -ErrorAction SilentlyContinue
        $step++
    }

    Write-Host ''
    Write-Host 'Done. Upload these files in Partner Center → your submission → Packages:' -ForegroundColor Green
    Get-ChildItem $outDir | ForEach-Object { Write-Host ("  {0}  ({1:N0} MB)" -f $_.FullName, ($_.Length / 1MB)) }
}
finally { Pop-Location }
