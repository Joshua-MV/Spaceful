<#
.SYNOPSIS
  Renders Microsoft Store listing art (poster, box art, tile icons) in Spaceful's brand style.
  Output: "Store screenshots\Store logos\".
#>
param([string]$OutDir = (Join-Path $PSScriptRoot '..\Store screenshots\Store logos'))

Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path

$graphite = [System.Drawing.Color]::FromArgb(255, 0x2A, 0x2A, 0x2C)
$canvas   = [System.Drawing.Color]::FromArgb(255, 0x1E, 0x1E, 0x20)
$paper    = [System.Drawing.Color]::FromArgb(255, 0xF2, 0xF0, 0xEC)
$muted    = [System.Drawing.Color]::FromArgb(255, 0xA9, 0xA6, 0xA1)
$sage     = [System.Drawing.Color]::FromArgb(255, 0x7D, 0xB8, 0xA3)

function New-RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [Math]::Min($r * 2, [Math]::Min($w, $h))
    $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure(); $p
}

# The Spaceful mark: graphite rounded tile with three sorted bars, the shortest in sage.
function Draw-Mark($g, [float]$ox, [float]$oy, [float]$s, [bool]$withTile = $true) {
    if ($withTile) { $g.FillPath((New-Object System.Drawing.SolidBrush $graphite), (New-RoundRect $ox $oy $s $s ($s * 0.225))) }
    $left = $ox + $s * 0.24; $inner = $s * 0.52; $barH = $s * 0.105; $gap = $s * 0.075
    $top = $oy + ($s - (3 * $barH + 2 * $gap)) / 2
    $widths = 1.0, 0.72, 0.44
    for ($i = 0; $i -lt 3; $i++) {
        $c = if ($i -eq 2) { $sage } else { $paper }
        $g.FillPath((New-Object System.Drawing.SolidBrush $c), (New-RoundRect $left ($top + $i * ($barH + $gap)) ($inner * $widths[$i]) $barH ($barH / 2)))
    }
}

function New-Canvas([int]$w, [int]$h, $background) {
    $bmp = New-Object System.Drawing.Bitmap($w, $h, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.TextRenderingHint = 'AntiAliasGridFit'
    $g.Clear($background)
    @($bmp, $g)
}

function Save([System.Drawing.Bitmap]$bmp, $g, [string]$name) {
    $bmp.Save((Join-Path $OutDir $name), [System.Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $bmp.Dispose()
    Write-Host "  $name"
}

function Draw-Centered($g, [string]$text, [string]$font, [float]$size, [System.Drawing.FontStyle]$style, $color, [float]$cx, [float]$y) {
    $f = New-Object System.Drawing.Font($font, $size, $style, [System.Drawing.GraphicsUnit]::Pixel)
    $m = $g.MeasureString($text, $f)
    $g.DrawString($text, $f, (New-Object System.Drawing.SolidBrush $color), ($cx - $m.Width / 2), $y)
    $f.Dispose()
}

$display = 'Segoe UI Variable Display'
if (-not ((New-Object System.Drawing.Text.InstalledFontCollection).Families.Name -contains $display)) { $display = 'Segoe UI' }

Write-Host "Writing to $OutDir"

# 9:16 poster art (1440 x 2160): mark, name and tagline on graphite.
$bmp, $g = New-Canvas 1440 2160 $canvas
Draw-Mark $g 470 640 500
Draw-Centered $g 'Spaceful' $display 190 ([System.Drawing.FontStyle]::Bold) $paper 720 1230
Draw-Centered $g 'Organise & clean up your PC' $display 72 ([System.Drawing.FontStyle]::Regular) $muted 720 1470
Save $bmp $g 'Poster art 1440x2160.png'

# 1:1 box art (2160 x 2160): the mark, large, on graphite.
$bmp, $g = New-Canvas 2160 2160 $canvas
Draw-Mark $g 480 480 1200 $false
Save $bmp $g 'Box art 2160x2160.png'

# Store display (tile) icons: full-bleed mark on transparent background.
foreach ($s in 300, 150, 71) {
    $bmp, $g = New-Canvas $s $s ([System.Drawing.Color]::Transparent)
    Draw-Mark $g 0 0 $s
    Save $bmp $g "App tile icon ${s}x${s}.png"
}
