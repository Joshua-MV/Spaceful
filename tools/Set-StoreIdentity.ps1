<#
.SYNOPSIS
  Puts your Microsoft Partner Center values into Spaceful. Run once, before building the Store package.

.DESCRIPTION
  Copy the values from Partner Center:
   • Apps and games → Spaceful → Product management → Product identity:
       Package/Identity/Name                 → -IdentityName
       Package/Identity/Publisher            → -Publisher
       Package/Properties/PublisherDisplayName → -PublisherDisplayName
   • Apps and games → Spaceful → Add-ons → Spaceful Premium → (top of the page) Store ID → -PremiumStoreId

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\Set-StoreIdentity.ps1 `
    -IdentityName "12345YourName.Spaceful" `
    -Publisher "CN=1A2B3C4D-5E6F-7A8B-9C0D-1E2F3A4B5C6D" `
    -PublisherDisplayName "Your Name" `
    -PremiumStoreId "9NABCDEFGHIJ"
#>
param(
    [Parameter(Mandatory)][string]$IdentityName,
    [Parameter(Mandatory)][string]$Publisher,
    [Parameter(Mandatory)][string]$PublisherDisplayName,
    [Parameter(Mandatory)][string]$PremiumStoreId
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')

# Validate formats so a typo can't produce a package that silently can't sell Premium.
if ($IdentityName -notmatch '^[A-Za-z0-9.\-]{3,50}$') { throw "IdentityName '$IdentityName' doesn't look like Partner Center's Package/Identity/Name (letters, digits, dots, hyphens)." }
if ($Publisher -notmatch '^CN=[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}$') { throw "Publisher must look like CN=XXXXXXXX-XXXX-XXXX-XXXX-XXXXXXXXXXXX (copy it exactly from Partner Center)." }
if ($Publisher -match '00000000-0000-0000-0000-000000000000') { throw 'That is the placeholder Publisher, not your real one.' }
if ([string]::IsNullOrWhiteSpace($PublisherDisplayName) -or $PublisherDisplayName.Length -gt 256) { throw 'PublisherDisplayName is required.' }
if ($PremiumStoreId -notmatch '^9[A-Za-z0-9]{11}$') { throw "PremiumStoreId must be the 12-character Store ID of the add-on (starts with 9), e.g. 9NABCDEFGHIJ." }
if ($PremiumStoreId -eq '9PREMIUMXXXX') { throw 'That is the placeholder Store ID.' }

$manifestPath = Join-Path $root 'src\Spaceful.App\Package.appxmanifest'
[xml]$manifest = [IO.File]::ReadAllText($manifestPath, [Text.Encoding]::UTF8)
$manifest.Package.Identity.Name = $IdentityName
$manifest.Package.Identity.Publisher = $Publisher
$manifest.Package.Properties.PublisherDisplayName = $PublisherDisplayName
$settings = New-Object System.Xml.XmlWriterSettings
$settings.Indent = $true; $settings.Encoding = New-Object System.Text.UTF8Encoding $true
$writer = [System.Xml.XmlWriter]::Create($manifestPath, $settings); $manifest.Save($writer); $writer.Dispose()

$licensePath = Join-Path $root 'src\Spaceful.Core\Licensing\LicenseService.cs'
$code = [IO.File]::ReadAllText($licensePath)
$code = [regex]::Replace($code, 'public const string PremiumStoreId = "[^"]*";', "public const string PremiumStoreId = `"$($PremiumStoreId.ToUpperInvariant())`";")
[IO.File]::WriteAllText($licensePath, $code, (New-Object System.Text.UTF8Encoding $true))

Write-Host 'Partner Center values saved:' -ForegroundColor Green
Write-Host "  Identity name:   $IdentityName"
Write-Host "  Publisher:       $Publisher"
Write-Host "  Display name:    $PublisherDisplayName"
Write-Host "  Premium add-on:  $($PremiumStoreId.ToUpperInvariant())"
Write-Host 'Next: powershell -ExecutionPolicy Bypass -File tools\Build-StorePackage.ps1'
