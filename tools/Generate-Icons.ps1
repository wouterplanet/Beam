<#
.SYNOPSIS
  Regenerates Beam application icons from the approved logo (assets/beam-logo.png).
.DESCRIPTION
  Crops the rounded-square mark (without the wordmark), masks the corners to transparency and writes:
    src/Beam.UI/Assets/beam.ico        (16, 20, 24, 32, 40, 48, 64, 128, 256 px; PNG-compressed entries)
    src/Beam.UI/Assets/beam-mark.png   (256 px)
    src/Beam.UI/Assets/beam-logo-480.png (full approved logo for the About window)
  Windows only (System.Drawing).
#>
[CmdletBinding()]
param(
    [string]$Logo = (Join-Path $PSScriptRoot '..\assets\beam-logo.png'),
    [string]$OutDir = (Join-Path $PSScriptRoot '..\src\Beam.UI\Assets')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

# Bounds of the rounded-square mark in the 1254x1254 approved logo.
$cropX = 258; $cropY = 176; $cropSize = 730; $radiusRatio = 0.19

$source = [System.Drawing.Bitmap]::FromFile((Resolve-Path $Logo))
try {
    # Full approved logo (with wordmark) downscaled for the About window.
    $about = New-Object System.Drawing.Bitmap 480, 480, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $ga = [System.Drawing.Graphics]::FromImage($about)
    $ga.InterpolationMode = 'HighQualityBicubic'
    $ga.DrawImage($source, 0, 0, 480, 480)
    $ga.Dispose()
    New-Item -ItemType Directory -Force $OutDir | Out-Null
    $about.Save((Join-Path $OutDir 'beam-logo-480.png'), [System.Drawing.Imaging.ImageFormat]::Png)
    $about.Dispose()

    $mark = New-Object System.Drawing.Bitmap $cropSize, $cropSize, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($mark)
    $g.SmoothingMode = 'AntiAlias'
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.Clear([System.Drawing.Color]::Transparent)
    $r = [int]($cropSize * $radiusRatio); $d = 2 * $r; $s = $cropSize - 1
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, $d, $d, 180, 90)
    $path.AddArc($s - $d, 0, $d, $d, 270, 90)
    $path.AddArc($s - $d, $s - $d, $d, $d, 0, 90)
    $path.AddArc(0, $s - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $g.SetClip($path)
    $g.DrawImage($source, (New-Object System.Drawing.Rectangle 0, 0, $cropSize, $cropSize), $cropX, $cropY, $cropSize, $cropSize, [System.Drawing.GraphicsUnit]::Pixel)
    $g.Dispose()
}
finally {
    $source.Dispose()
}

function Resize-Mark([System.Drawing.Bitmap]$bmp, [int]$size) {
    $out = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($out)
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.PixelOffsetMode = 'HighQuality'
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.DrawImage($bmp, 0, 0, $size, $size)
    $g.Dispose()
    return $out
}

New-Item -ItemType Directory -Force $OutDir | Out-Null
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = @()
foreach ($size in $sizes) {
    $resized = Resize-Mark $mark $size
    $ms = New-Object System.IO.MemoryStream
    $resized.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($size -eq 256) { $resized.Save((Join-Path $OutDir 'beam-mark.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $resized.Dispose()
    $images += , @($size, $ms.ToArray())
}
$mark.Dispose()

$ico = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $ico
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$images.Count)
$offset = 6 + (16 * $images.Count)
foreach ($img in $images) {
    $size = $img[0]; $bytes = $img[1]
    $dim = if ($size -ge 256) { 0 } else { $size }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$bytes.Length); $w.Write([uint32]$offset)
    $offset += $bytes.Length
}
foreach ($img in $images) { $w.Write([byte[]]$img[1]) }
$w.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $OutDir 'beam.ico'), $ico.ToArray())
Write-Host "Wrote $(Join-Path $OutDir 'beam.ico') and beam-mark.png"
