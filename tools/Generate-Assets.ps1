<#
.SYNOPSIS
  Renders every Spaceful icon, tile and splash asset from one vector definition.
.DESCRIPTION
  The Spaceful mark is a graphite rounded square holding three left-aligned bars of
  decreasing length (a list, sorted). The shortest bar uses the sage accent.
  Run with Windows PowerShell 5.1 (uses System.Drawing):  powershell -File tools\Generate-Assets.ps1
#>
param([string]$OutDir = (Join-Path $PSScriptRoot '..\src\Spaceful.App\Assets'))

Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force $OutDir | Out-Null

$graphite = [System.Drawing.Color]::FromArgb(255, 0x2A, 0x2A, 0x2C)
$paper    = [System.Drawing.Color]::FromArgb(255, 0xF2, 0xF0, 0xEC)
$sage     = [System.Drawing.Color]::FromArgb(255, 0x7D, 0xB8, 0xA3)

function New-RoundedPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [Math]::Min($r * 2, [Math]::Min($w, $h))
    if ($d -le 0) { $p.AddRectangle((New-Object System.Drawing.RectangleF($x, $y, $w, $h))); return $p }
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

# Draws the mark into a square of side $s at ($ox,$oy).
function Draw-Mark($g, [float]$ox, [float]$oy, [float]$s) {
    $tile = New-RoundedPath $ox $oy $s $s ($s * 0.225)
    $g.FillPath((New-Object System.Drawing.SolidBrush $graphite), $tile)

    $left = $ox + $s * 0.24
    $inner = $s * 0.52
    $barH = [Math]::Max(1.0, $s * 0.105)
    $gap = $s * 0.075
    $top = $oy + ($s - (3 * $barH + 2 * $gap)) / 2
    $widths = @(1.0, 0.72, 0.44)
    for ($i = 0; $i -lt 3; $i++) {
        $color = if ($i -eq 2) { $sage } else { $paper }
        $bar = New-RoundedPath $left ($top + $i * ($barH + $gap)) ($inner * $widths[$i]) $barH ($barH / 2)
        $g.FillPath((New-Object System.Drawing.SolidBrush $color), $bar)
    }
}

function New-Canvas([int]$w, [int]$h) {
    $bmp = New-Object System.Drawing.Bitmap($w, $h, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.Clear([System.Drawing.Color]::Transparent)
    return @($bmp, $g)
}

# Icon-style asset: mark fills most of the square.
function Save-Icon([int]$size, [string]$name, [float]$fill = 0.92) {
    $bmp, $g = New-Canvas $size $size
    $s = $size * $fill
    Draw-Mark $g (($size - $s) / 2) (($size - $s) / 2) $s
    $bmp.Save((Join-Path $OutDir $name), [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
}

# Tile-style asset: mark centred with generous padding on a transparent canvas.
function Save-Tile([int]$w, [int]$h, [string]$name, [float]$ratio = 0.5) {
    $bmp, $g = New-Canvas $w $h
    $s = [Math]::Min($w, $h) * $ratio
    Draw-Mark $g (($w - $s) / 2) (($h - $s) / 2) $s
    $bmp.Save((Join-Path $OutDir $name), [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
}

$scales = @{ 100 = 1.0; 125 = 1.25; 150 = 1.5; 200 = 2.0; 400 = 4.0 }
foreach ($scale in $scales.Keys) {
    $f = $scales[$scale]
    Save-Icon ([int](44 * $f)) "Square44x44Logo.scale-$scale.png"
    Save-Tile ([int](150 * $f)) ([int](150 * $f)) "Square150x150Logo.scale-$scale.png" 0.48
    Save-Tile ([int](310 * $f)) ([int](150 * $f)) "Wide310x150Logo.scale-$scale.png" 0.48
    Save-Tile ([int](71 * $f)) ([int](71 * $f)) "SmallTile.scale-$scale.png" 0.62
    Save-Tile ([int](310 * $f)) ([int](310 * $f)) "LargeTile.scale-$scale.png" 0.44
    Save-Tile ([int](620 * $f)) ([int](300 * $f)) "SplashScreen.scale-$scale.png" 0.36
    Save-Icon ([int](50 * $f)) "StoreLogo.scale-$scale.png" 0.96
}

foreach ($t in 16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256) {
    Save-Icon $t "Square44x44Logo.targetsize-$t.png"
    Save-Icon $t "Square44x44Logo.altform-unplated_targetsize-$t.png"
    Save-Icon $t "Square44x44Logo.altform-lightunplated_targetsize-$t.png"
}

# Title bar glyph used inside the app.
Save-Icon 64 "SpacefulMark.png" 1.0

# Multi-resolution .ico (PNG-compressed entries) for the executable and window.
$icoSizes = 16, 20, 24, 32, 40, 48, 64, 256
$pngs = foreach ($s in $icoSizes) {
    $bmp, $g = New-Canvas $s $s
    Draw-Mark $g 0 0 $s
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    , $ms.ToArray()
}
$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter($out)
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$icoSizes.Count)
$offset = 6 + 16 * $icoSizes.Count
for ($i = 0; $i -lt $icoSizes.Count; $i++) {
    $s = $icoSizes[$i]
    $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32)
    $w.Write([UInt32]$pngs[$i].Length); $w.Write([UInt32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $OutDir 'Spaceful.ico'), $out.ToArray())

Write-Host "Assets written to $OutDir"
