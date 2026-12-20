# Builds "MinuAI Pro" wordmarks by compositing a PRO pill onto the existing
# brand PNGs. Originals stay untouched in MinuAI-Logo\; the copies in
# src\MinuAI.Ui\wwwroot\assets\ are overwritten in place (same filenames, so no
# code references change).
param(
  [string]$Root = (Split-Path $PSScriptRoot -Parent),
  [string]$Assets = (Join-Path (Split-Path $PSScriptRoot -Parent) 'MinuAI-Logo')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

# Brand palette sampled from the wordmark ink (see MinuAI-Logo analysis):
# dominant indigo and the teal accent.
$Indigo = [System.Drawing.Color]::FromArgb(56, 92, 214)
$Teal   = [System.Drawing.Color]::FromArgb(20, 168, 168)
$White  = [System.Drawing.Color]::White

function New-Pill([int]$x, [int]$y, [int]$w, [int]$h) {
  # Two 180-degree arcs joined by CloseFigure already trace the full pill
  # outline; adding the body rectangle on top would hollow it out under
  # the default Alternate fill mode.
  $path = New-Object System.Drawing.Drawing2D.GraphicsPath
  $path.AddArc($x, $y, $h, $h, 90, 180)                    # left cap
  $path.AddArc(($x + $w - $h), $y, $h, $h, 270, 180)       # right cap
  $path.CloseFigure()
  return $path
}

function Measure-Text([System.Drawing.Graphics]$g, [string]$text, [System.Drawing.Font]$font) {
  $sf = New-Object System.Drawing.StringFormat
  $sf.Alignment = [System.Drawing.StringAlignment]::Center
  $sf.LineAlignment = [System.Drawing.StringAlignment]::Center
  $sz = $g.MeasureString($text, $font, [int]::MaxValue, $sf)
  $sf.Dispose()
  return $sz
}

function Draw-Badge([System.Drawing.Graphics]$g, [int]$x, [int]$y, [int]$w, [int]$h,
                    [string]$text, [System.Drawing.Font]$font) {
  $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
  $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAlias
  $pill = New-Pill $x $y $w $h
  $rect = New-Object System.Drawing.Rectangle($x, $y, $w, $h)
  $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect, $Indigo, $Teal, 0.0)
  $g.FillPath($brush, $pill)
  $brush.Dispose()
  $sf = New-Object System.Drawing.StringFormat
  $sf.Alignment = [System.Drawing.StringAlignment]::Center
  $sf.LineAlignment = [System.Drawing.StringAlignment]::Center
  # Draw twice with a small offset: faux-bold, so the badge text has weight
  # even when the variable font renders its default (Regular) instance.
  $g.DrawString($text, $font, [System.Drawing.Brushes]::White, (New-Object System.Drawing.RectangleF($x, ($y - 2), $w, $h)), $sf)
  $g.DrawString($text, $font, [System.Drawing.Brushes]::White, (New-Object System.Drawing.RectangleF(($x + 2), $y, $w, $h)), $sf)
  $sf.Dispose()
  $pill.Dispose()
}

# Persian family from the shipped variable font (default Regular instance).
$faFonts = New-Object System.Drawing.Text.PrivateFontCollection
$faFonts.AddFontFile((Join-Path $Root 'src\MinuAI.Ui\wwwroot\assets\fonts\Vazirmatn-Variable.ttf'))
$faFamily = $faFonts.Families[0]

function Compose([string]$srcPath, [string]$dstPath, [bool]$badgeOnLeft,
                 [int]$inkX0, [int]$inkX1, [int]$inkCy, [int]$pillH, [float]$fontPx,
                 [System.Drawing.Font]$font) {
  $src = [System.Drawing.Image]::FromFile($srcPath)
  $w = $src.Width; $h = $src.Height
  $tmp = New-Object System.Drawing.Bitmap(2400, 1400)
  $tg = [System.Drawing.Graphics]::FromImage($tmp)
  $textSize = Measure-Text $tg $script:BadgeText $font
  $tg.Dispose(); $tmp.Dispose()
  $pillW = [int]($textSize.Width + $pillH * 0.55)
  $gap = 70
  $sidePad = if ($badgeOnLeft) { $inkX0 } else { $w - $inkX1 }
  $newW = if ($badgeOnLeft) { $sidePad + $pillW + $gap + $w } else { $w + $gap + $pillW + $sidePad }
  $out = New-Object System.Drawing.Bitmap($newW, $h)
  $g = [System.Drawing.Graphics]::FromImage($out)
  $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
  if ($badgeOnLeft) {
    $g.DrawImage($src, ($sidePad + $pillW + $gap), 0, $w, $h)
    Draw-Badge $g $sidePad ([int]($inkCy - $pillH / 2)) $pillW $pillH $script:BadgeText $font
  } else {
    $g.DrawImage($src, 0, 0, $w, $h)
    Draw-Badge $g ($inkX1 + $gap) ([int]($inkCy - $pillH / 2)) $pillW $pillH $script:BadgeText $font
  }
  $g.Dispose()
  $out.Save($dstPath, [System.Drawing.Imaging.ImageFormat]::Png)
  $out.Dispose(); $src.Dispose()
  Write-Host ($dstPath + ' -> ' + $newW + 'x' + $h + ' (pill ' + $pillW + 'x' + $pillH + ')')
}

$faFont = New-Object System.Drawing.Font($faFamily, 140, [System.Drawing.FontStyle]::Regular, [System.Drawing.GraphicsUnit]::Pixel)
$script:BadgeText = [char]0x067E + [char]0x0631 + [char]0x0648   # Â«Ù¾Ø±ÙˆÂ»
Compose (Join-Path $Assets 'MinuAI-fa.png') (Join-Path $Root 'src\MinuAI.Ui\wwwroot\assets\MinuAI-fa.png') $true  76 1724 288 200 140 $faFont

$enFont = New-Object System.Drawing.Font('Segoe UI', 150, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
$script:BadgeText = 'PRO'
Compose (Join-Path $Assets 'MinuAI-en.png') (Join-Path $Root 'src\MinuAI.Ui\wwwroot\assets\MinuAI-en.png') $false 100 1910 357 220 150 $enFont
