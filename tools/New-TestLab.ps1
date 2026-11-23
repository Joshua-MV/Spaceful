<#
.SYNOPSIS
  Creates a disposable folder of fake files for testing Spaceful by hand or with Run-UiTests.ps1.
  Every file here is generated; nothing is copied from your real folders. Safe to delete afterwards.
.PARAMETER Path
  Where to create the lab. Default: %USERPROFILE%\SpacefulTestLab (re-created from scratch each run).
#>
param([string]$Path = (Join-Path $env:USERPROFILE 'SpacefulTestLab'))

$ErrorActionPreference = 'Stop'
if (Test-Path $Path) {
    # rmdir /s never follows junctions, unlike some PowerShell versions of Remove-Item.
    Get-ChildItem $Path -Recurse -Force -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Attributes = 'Normal' } catch {} }
    cmd /c rmdir /s /q "`"$Path`""
}

function New-TextFile([string]$rel, [string]$text, [int]$daysOld = 10) {
    $full = Join-Path $Path $rel
    New-Item -ItemType Directory -Force (Split-Path $full) | Out-Null
    [IO.File]::WriteAllText($full, $text)
    (Get-Item $full).LastWriteTime = (Get-Date).AddDays(-$daysOld)
    $full
}

function New-BinaryFile([string]$rel, [int]$bytes, [int]$seed, [int]$daysOld = 10) {
    $full = Join-Path $Path $rel
    New-Item -ItemType Directory -Force (Split-Path $full) | Out-Null
    $data = New-Object byte[] $bytes
    (New-Object Random $seed).NextBytes($data)
    [IO.File]::WriteAllBytes($full, $data)
    (Get-Item $full).LastWriteTime = (Get-Date).AddDays(-$daysOld)
    $full
}

function New-BigFile([string]$rel, [long]$megabytes) {
    $full = Join-Path $Path $rel
    New-Item -ItemType Directory -Force (Split-Path $full) | Out-Null
    $fs = [IO.File]::Create($full); $fs.SetLength($megabytes * 1MB); $fs.Dispose()
    (Get-Item $full).LastWriteTime = (Get-Date).AddDays(-400)
    $full
}

# --- Duplicates ---------------------------------------------------------------
# Group A: the same 300 KB photo in three places with different names.
$photo = New-Object byte[] (300KB); (New-Object Random 7).NextBytes($photo)
foreach ($rel in 'Duplicates\Holiday\beach.jpg', 'Duplicates\Backup\beach (copy).jpg', 'Duplicates\Phone import\IMG_0042.jpg') {
    $full = Join-Path $Path $rel; New-Item -ItemType Directory -Force (Split-Path $full) | Out-Null
    [IO.File]::WriteAllBytes($full, $photo)
}
# Group B: a 1 MB PDF twice.
$pdf = New-Object byte[] (1MB); (New-Object Random 8).NextBytes($pdf)
foreach ($rel in 'Duplicates\Work\report.pdf', 'Duplicates\Backup\report-final.pdf') {
    $full = Join-Path $Path $rel; New-Item -ItemType Directory -Force (Split-Path $full) | Out-Null
    [IO.File]::WriteAllBytes($full, $pdf)
}
# Traps that must NOT be reported as duplicates:
New-TextFile 'Duplicates\Work\notes.txt' ('Version one of my notes. ' * 5000) | Out-Null       # same name,
New-TextFile 'Duplicates\Backup\notes.txt' ('Version two of my notes! ' * 5000) | Out-Null     # different content
New-BinaryFile 'Duplicates\Work\same-size-1.bin' 200KB 11 | Out-Null                             # same size,
New-BinaryFile 'Duplicates\Work\same-size-2.bin' 200KB 12 | Out-Null                             # different content
# A developer folder: duplicates inside it must be skipped by default.
New-BinaryFile 'Duplicates\Project\node_modules\lib\a.dll' 150KB 13 | Out-Null
New-BinaryFile 'Duplicates\Project\node_modules\lib2\a.dll' 150KB 13 | Out-Null

# --- Large files ----------------------------------------------------------------
New-BigFile 'Large\Old game backup.iso' 520 | Out-Null
New-BigFile 'Large\Videos\Wedding.mp4' 130 | Out-Null
New-BigFile 'Large\Videos\Birthday.mp4' 110 | Out-Null
New-BinaryFile 'Large\small.txt' 4KB 14 | Out-Null

# --- Organise --------------------------------------------------------------------
foreach ($f in 'photo1.jpg', 'photo2.png', 'scan.pdf', 'budget.xlsx', 'song.mp3', 'clip.mp4', 'backup.zip', 'setup.exe', 'mystery.xyz') {
    New-BinaryFile "Messy folder\$f" 20KB ($f.Length) 5 | Out-Null
}
New-BinaryFile 'Messy folder\Images\photo1.jpg' 5KB 99 5 | Out-Null          # name clash: must become "photo1 (2).jpg"
New-BinaryFile 'Messy folder\still-downloading.zip.crdownload' 5KB 98 5 | Out-Null   # must be skipped
New-BinaryFile 'Old stuff\tax-2019.pdf' 10KB 21 900 | Out-Null
New-BinaryFile 'Old stuff\letter-2020.docx' 10KB 22 700 | Out-Null
New-BinaryFile 'Old stuff\this-month.docx' 10KB 23 3 | Out-Null

# --- Safety traps ------------------------------------------------------------------
$sys = New-BinaryFile 'Safety\pretend-system-file.dat' 1KB 31
(Get-Item $sys).Attributes = 'System'
New-BinaryFile 'Safety\locked.bin' 2KB 32 | Out-Null
New-BinaryFile 'Safety\delete-me.txt' 1KB 33 | Out-Null
New-BinaryFile 'Safety\delete-me-too.txt' 1KB 34 | Out-Null
New-TextFile 'Safety\run-me.bat' '@echo This should never be run by Spaceful' | Out-Null
cmd /c mklink /J "$Path\Safety\loop-back" "$Path" | Out-Null                     # junction loop

# --- Explore -----------------------------------------------------------------------
foreach ($i in 1..30) { New-BinaryFile ("Explore\File {0:D2}.txt" -f $i) (1KB * $i) (40 + $i) $i | Out-Null }
New-Item -ItemType Directory -Force "$Path\Explore\Empty folder" | Out-Null

$files = (Get-ChildItem $Path -Recurse -File -Force -ErrorAction SilentlyContinue | Where-Object { $_.FullName -notlike "*loop-back*" })
"Test lab ready: $Path  ($($files.Count) files, {0:N0} MB)" -f (($files | Measure-Object Length -Sum).Sum / 1MB)
