<#
.SYNOPSIS
  Builds one Store package (x64 or ARM64) and checks it before upload. Exits 1 if anything is wrong.
.DESCRIPTION
  Fails if the package contains:
   • your Windows user name, profile path or this project's path (privacy)
   • the development licence simulator or the Debug-only data-folder switch (no free Premium)
   • any capability other than runFullTrust
   • placeholder Partner Center identity or Premium add-on ID (Premium could never be sold)
.PARAMETER AllowPlaceholder
  Developer use only: lets the build run with placeholder IDs to check everything else. The result
  is still reported as FAILED, so such a package can never be mistaken for an uploadable one.
#>
param([ValidateSet('x64', 'ARM64')][string]$Platform = 'x64', [switch]$AllowPlaceholder)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$env:PATH = "$env:LOCALAPPDATA\Microsoft\dotnet;$env:PATH"
$rid = if ($Platform -eq 'ARM64') { 'win-arm64' } else { 'win-x64' }
Push-Location $root
try {
    Write-Host "Building Store package ($Platform)..." -ForegroundColor Cyan
    $extra = @(); if ($AllowPlaceholder) { $extra += '-p:AllowPlaceholderIdentity=true' }
    $out = dotnet build src/Spaceful.App -c Release -p:SpacefulMsix=true -p:Platform=$Platform -p:RuntimeIdentifier=$rid @extra -v q 2>&1
    if ($LASTEXITCODE -ne 0) {
        $out | Select-String ' error ' | ForEach-Object { Write-Host $_.Line -ForegroundColor Red }
        throw "Store build failed ($Platform)"
    }

    $upload = Get-ChildItem artifacts\AppPackages -Filter "*_$($Platform.ToLowerInvariant()).msixupload" -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $upload) { $upload = Get-ChildItem artifacts\AppPackages -Filter "*_$Platform.msixupload" | Sort-Object LastWriteTime -Descending | Select-Object -First 1 }
    if (-not $upload) { throw "No .msixupload produced for $Platform" }

    $work = Join-Path $env:TEMP ('SpacefulVerify-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory $work | Out-Null
    Copy-Item $upload.FullName (Join-Path $work 'u.zip'); Expand-Archive (Join-Path $work 'u.zip') (Join-Path $work 'upload')
    $msix = Get-ChildItem (Join-Path $work 'upload') -Filter *.msix | Select-Object -First 1
    Copy-Item $msix.FullName (Join-Path $work 'p.zip'); Expand-Archive (Join-Path $work 'p.zip') (Join-Path $work 'pkg')
    $pkg = Join-Path $work 'pkg'

    $forbidden = [ordered]@{
        'Windows user name'        = $env:USERNAME
        'User profile path'        = $env:USERPROFILE
        'Project path'             = $root.Path
        'Licence simulator'        = 'DevelopmentStoreGateway'
        'Debug data-folder switch' = 'SPACEFUL_DATA_DIR'
        'Placeholder add-on ID'    = '9PREMIUMXXXX'
    }
    # Values the publisher chose to make public (shown in the Store) are not leaks, even if they
    # happen to contain the Windows user name (a display name can contain the user name as a substring).
    $declared = [xml](Get-Content (Join-Path $pkg 'AppxManifest.xml') -Raw)
    $publicValues = @($declared.Package.Identity.Name, $declared.Package.Identity.Publisher, $declared.Package.Properties.PublisherDisplayName) |
        Where-Object { $_ } | Sort-Object Length -Descending
    function Remove-PublicValues([string]$text) {
        foreach ($v in $publicValues) { $text = [regex]::Replace($text, [regex]::Escape($v), '', 'IgnoreCase') }
        $text
    }

    $failures = 0
    $files = Get-ChildItem $pkg -Recurse -File | Where-Object { $_.Extension -in '.dll', '.exe', '.pri', '.xbf', '.json', '.xml', '.winmd' }
    foreach ($check in $forbidden.GetEnumerator()) {
        $needle = $check.Value
        $hits = foreach ($f in $files) {
            $bytes = [IO.File]::ReadAllBytes($f.FullName)
            $ascii = Remove-PublicValues ([Text.Encoding]::ASCII.GetString($bytes))
            $utf16 = Remove-PublicValues ([Text.Encoding]::Unicode.GetString($bytes))
            if ($ascii.IndexOf($needle, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or $utf16.IndexOf($needle, [StringComparison]::OrdinalIgnoreCase) -ge 0) { $f.Name }
        }
        if ($hits) { $failures++; Write-Host ("FAIL  {0}: found in {1}" -f $check.Key, (($hits | Select-Object -Unique) -join ', ')) -ForegroundColor Red }
        else { Write-Host ("PASS  {0} not present" -f $check.Key) -ForegroundColor Green }
    }

    $manifest = [xml](Get-Content (Join-Path $pkg 'AppxManifest.xml') -Raw)
    $caps = @($manifest.Package.Capabilities.ChildNodes | ForEach-Object { $_.Name })
    if ($caps.Count -eq 1 -and $caps[0] -eq 'runFullTrust') { Write-Host 'PASS  Only the runFullTrust capability is requested' -ForegroundColor Green }
    else { $failures++; Write-Host "FAIL  Unexpected capabilities: $($caps -join ', ')" -ForegroundColor Red }

    if ($manifest.Package.Identity.Publisher -like '*00000000-0000*') { $failures++; Write-Host 'FAIL  Partner Center identity is still the placeholder (run tools\Set-StoreIdentity.ps1)' -ForegroundColor Red }
    else { Write-Host "PASS  Partner Center identity set ($($manifest.Package.Identity.Name))" -ForegroundColor Green }

    # The package must carry exactly the identity in the source manifest (guards against stale builds).
    $source = [xml][IO.File]::ReadAllText((Join-Path $root 'src\Spaceful.App\Package.appxmanifest'), [Text.Encoding]::UTF8)
    $same = $manifest.Package.Identity.Name -eq $source.Package.Identity.Name -and
            $manifest.Package.Identity.Publisher -eq $source.Package.Identity.Publisher -and
            $manifest.Package.Properties.PublisherDisplayName -eq $source.Package.Properties.PublisherDisplayName -and
            $manifest.Package.Identity.Version -eq $source.Package.Identity.Version
    if ($same) { Write-Host 'PASS  Package identity matches Package.appxmanifest exactly' -ForegroundColor Green }
    else { $failures++; Write-Host "FAIL  Package identity ($($manifest.Package.Identity.Name)) differs from Package.appxmanifest ($($source.Package.Identity.Name)) - stale build" -ForegroundColor Red }

    # The Premium add-on ID compiled into the app must be the one in the source code.
    $storeId = [regex]::Match([IO.File]::ReadAllText((Join-Path $root 'src\Spaceful.Core\Licensing\LicenseService.cs')), 'PremiumStoreId = "([^"]+)"').Groups[1].Value
    # Constants are copied into the DLL that uses them, so search all of Spaceful's own DLLs.
    $found = Get-ChildItem $pkg -Filter 'Spaceful*.dll' | Where-Object {
        $b = [IO.File]::ReadAllBytes($_.FullName)
        [Text.Encoding]::Unicode.GetString($b).Contains($storeId) -or [Text.Encoding]::ASCII.GetString($b).Contains($storeId)
    }
    if ($found) { Write-Host "PASS  Premium add-on ID $storeId compiled in ($(($found | ForEach-Object Name) -join ', '))" -ForegroundColor Green }
    else { $failures++; Write-Host "FAIL  Premium add-on ID $storeId not found in the app" -ForegroundColor Red }

    $version = $manifest.Package.Identity.Version
    if ($version -match '\.0$') { Write-Host "PASS  Version $version (Store requires the last number to be 0)" -ForegroundColor Green }
    else { $failures++; Write-Host "FAIL  Version $version must end in .0 for the Store" -ForegroundColor Red }

    Remove-Item $work -Recurse -Force
    if ($failures -gt 0) { Write-Host "$failures check(s) failed - do NOT upload this package." -ForegroundColor Red; exit 1 }
    Write-Host "Package OK: $($upload.FullName)" -ForegroundColor Green
}
finally { Pop-Location }
