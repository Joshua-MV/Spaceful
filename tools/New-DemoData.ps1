<#
.SYNOPSIS
  Creates C:\SpacefulDemo, a realistic-looking set of sample files for Store screenshots.
.DESCRIPTION
  Files are NTFS sparse files: they report realistic sizes (tens of GB in total) but use almost no
  real disk space. Nothing personal appears in paths or names. Delete with -Remove when done.
#>
param([string]$Path = 'C:\SpacefulDemo', [switch]$Remove)

$ErrorActionPreference = 'Stop'
if (Test-Path $Path) { cmd /c rmdir /s /q "`"$Path`"" }
if ($Remove) { "Removed $Path"; return }

Add-Type @"
using System; using System.IO; using System.Runtime.InteropServices; using Microsoft.Win32.SafeHandles;
public static class Sparse {
  [DllImport("kernel32.dll", SetLastError=true)]
  static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr inBuf, uint inSize, IntPtr outBuf, uint outSize, out uint ret, IntPtr ov);
  public static void Create(string path, long length) {
    Directory.CreateDirectory(Path.GetDirectoryName(path));
    using (var fs = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None)) {
      uint r; DeviceIoControl(fs.SafeFileHandle, 0x000900C4, IntPtr.Zero, 0, IntPtr.Zero, 0, out r, IntPtr.Zero); // FSCTL_SET_SPARSE
      fs.SetLength(length);
    }
  }
}
"@

$rand = New-Object Random 2026
$used = @{}
function New-Demo([string]$rel, [long]$approxBytes, [int]$daysOld) {
    # Every file gets a unique size so only deliberate copies count as duplicates.
    $size = [long]($approxBytes * (0.75 + $rand.NextDouble() * 0.5))
    while ($used.ContainsKey($size)) { $size++ }
    $used[$size] = $true
    $full = Join-Path $Path $rel
    [Sparse]::Create($full, $size)
    (Get-Item $full).LastWriteTime = (Get-Date).AddDays(-$daysOld).AddMinutes(-$rand.Next(0, 1440))
    $full
}
function Copy-Demo([string]$from, [string]$toRel) {
    $src = Get-Item $from
    $full = Join-Path $Path $toRel
    [Sparse]::Create($full, $src.Length)
    (Get-Item $full).LastWriteTime = $src.LastWriteTime.AddDays(2)
}

$MB = 1MB; $GB = 1GB
$places = 'Lisbon', 'Kyoto', 'Highlands', 'Lake District', 'Barcelona'
$photos = @()
foreach ($i in 1..140) { $photos += New-Demo ("Photos\2024\IMG_{0:D4}.jpg" -f (2000 + $i)) (4.2 * $MB) ($rand.Next(30, 330)) }
foreach ($i in 1..110) { $photos += New-Demo ("Photos\2023\IMG_{0:D4}.jpg" -f (1000 + $i)) (3.8 * $MB) ($rand.Next(400, 700)) }
foreach ($p in $places) { foreach ($i in 1..24) { $photos += New-Demo ("Photos\Trips\$p\$p {0:D2}.heic" -f $i) (2.9 * $MB) ($rand.Next(60, 600)) } }
foreach ($i in 1..6) { New-Demo ("Photos\Edits\Panorama {0}.psd" -f $i) (480 * $MB) ($rand.Next(20, 200)) | Out-Null }

foreach ($v in 'Birthday party', 'Graduation', 'Summer holiday', 'Wedding highlights', 'First steps') { New-Demo "Videos\Family\$v.mp4" (3.1 * $GB) ($rand.Next(40, 900)) | Out-Null }
foreach ($i in 1..8) { New-Demo ("Videos\Drone footage\DJI_{0:D4}.mp4" -f (100 + $i)) (1.6 * $GB) ($rand.Next(90, 400)) | Out-Null }
foreach ($i in 1..12) { New-Demo ("Videos\Screen recordings\Recording {0:D2}.mp4" -f $i) (240 * $MB) ($rand.Next(5, 120)) | Out-Null }

foreach ($a in 'Coastal Drive', 'Night Shift', 'Paper Lanterns', 'Northern Lights') { foreach ($t in 1..12) { New-Demo ("Music\$a\{0:D2} Track.flac" -f $t) (34 * $MB) ($rand.Next(200, 1500)) | Out-Null } }
foreach ($t in 1..90) { New-Demo ("Music\Singles\Single {0:D3}.mp3" -f $t) (8 * $MB) ($rand.Next(100, 1500)) | Out-Null }

$docs = 'Quarterly report.pdf', 'Budget 2025.xlsx', 'Project plan.docx', 'Invoice 1042.pdf', 'Invoice 1043.pdf', 'Meeting notes.docx', 'Presentation.pptx', 'Contract.pdf', 'Manual.pdf', 'Roadmap.pptx'
foreach ($d in $docs) { New-Demo "Documents\Work\$d" (2.4 * $MB) ($rand.Next(10, 300)) | Out-Null }
foreach ($y in 2021..2024) { New-Demo "Documents\Taxes\Tax return $y.pdf" (1.1 * $MB) (365 * (2025 - $y)) | Out-Null }
New-Demo 'Documents\Archive\Old scans.zip' (2.2 * $GB) 1200 | Out-Null

# Downloads: a realistic mess for the Organise preview.
$downloads = 'Screenshot 2025-03-02.png', 'Screenshot 2025-03-14.png', 'boarding-pass.pdf', 'lease-agreement.pdf', 'photo-edit.jpg',
             'wallpaper.jpg', 'presentation-final.pptx', 'recipes.docx', 'podcast-episode.mp3', 'tutorial.mp4', 'fonts.zip',
             'project-assets.zip', 'setup-editor.exe', 'driver-installer.msi', 'ubuntu-24.04.iso', 'notes.txt', 'data-export.csv'
foreach ($d in $downloads) {
    $size = switch -Wildcard ($d) { '*.iso' { 5.8 * $GB } '*.mp4' { 850 * $MB } '*.exe' { 210 * $MB } '*.msi' { 95 * $MB } '*.zip' { 340 * $MB } default { 3 * $MB } }
    New-Demo "Downloads\$d" $size ($rand.Next(3, 400)) | Out-Null
}

New-Demo 'Games\Backups\World Save Archive.pak' (14 * $GB) 500 | Out-Null
New-Demo 'Games\Backups\Mods Collection.zip' (3.4 * $GB) 300 | Out-Null

# Duplicates: a forgotten phone backup holding copies of real photos, plus copies in Downloads.
foreach ($p in ($photos | Select-Object -First 60)) { Copy-Demo $p ("Backups\Phone backup 2024\" + (Split-Path $p -Leaf)) }
foreach ($p in ($photos | Select-Object -Skip 150 -First 25)) { Copy-Demo $p ("Backups\Old laptop\Pictures\" + (Split-Path $p -Leaf)) }
Copy-Demo (Join-Path $Path 'Videos\Family\Wedding highlights.mp4') 'Backups\Old laptop\Videos\wedding_final_v2.mp4'
Copy-Demo (Join-Path $Path 'Documents\Work\Quarterly report.pdf') 'Downloads\Quarterly report (1).pdf'

$files = Get-ChildItem $Path -Recurse -File
"Demo ready: $Path  ({0:N0} files, {1:N1} GB shown, almost no real disk used)" -f $files.Count, (($files | Measure-Object Length -Sum).Sum / 1GB)
