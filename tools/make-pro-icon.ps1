# Builds the "MinuAI Pro" application icon: the brand symbol with a white
# "PRO" chip in the empty lower-left corner of the mark.
# Frames are uncompressed 32bpp DIBs (see make-icon.ps1) so System.Drawing,
# the taskbar, Explorer and the installer all read them correctly.
param(
  [string]$Root = (Split-Path $PSScriptRoot -Parent)
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$source = Join-Path $Root 'MinuAI-Logo\MinuAI-symbol.png'
$targets = @(
  (Join-Path $Root 'src\MinuAI.Desktop\Assets\MinuAI.ico'),
  (Join-Path $Root 'src\MinuAI.Ui\wwwroot\assets\MinuAI.ico')
)
$sizes = @(16, 24, 32, 48, 64, 128, 256)

$White = [System.Drawing.Color]::White
$Ink = [System.Drawing.Color]::FromArgb(48, 89, 216)

function New-Pill([single]$x, [single]$y, [single]$w, [single]$h) {
  $path = New-Object System.Drawing.Drawing2D.GraphicsPath
  $path.AddArc($x, $y, $h, $h, 90, 180)
  $path.AddArc(($x + $w - $h), $y, $h, $h, 270, 180)
  $path.CloseFigure()
  return $path
}

function Draw-Badge([System.Drawing.Graphics]$g, [int]$size) {
  # The mark is empty in its lower-left corner, so the chip sits there
  # without covering any part of the logo.
  $withText = $size -ge 48
  $pillW = [single]($size * $(if ($withText) { 0.52 } else { 0.46 }))
  $pillH = [single]($size * $(if ($withText) { 0.26 } else { 0.20 }))
  $x = [single]($size * 0.03)
  $y = [single]($size - $pillH - $size * 0.03)

  $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
  $pill = New-Pill $x $y $pillW $pillH
  $g.FillPath([System.Drawing.Brushes]::White, $pill)
  $pill.Dispose()

  if (-not $withText) { return }

  $font = New-Object System.Drawing.Font('Segoe UI', [single]($pillH * 0.62),
    [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
  $sf = New-Object System.Drawing.StringFormat
  $sf.Alignment = [System.Drawing.StringAlignment]::Center
  $sf.LineAlignment = [System.Drawing.StringAlignment]::Center
  $rect = New-Object System.Drawing.RectangleF($x, $y, $pillW, $pillH)
  $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAlias
  $g.DrawString('PRO', $font, (New-Object System.Drawing.SolidBrush($Ink)), $rect, $sf)
  $sf.Dispose()
  $font.Dispose()
}

$src = [System.Drawing.Image]::FromFile($source)
$frames = @()

foreach ($size in $sizes) {
  $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
  $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
  $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
  $g.Clear([System.Drawing.Color]::Transparent)
  $g.DrawImage($src, 0, 0, $size, $size)
  Draw-Badge $g $size
  $g.Dispose()

  $rect = New-Object System.Drawing.Rectangle(0, 0, $size, $size)
  $data = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly,
    [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $stride = $data.Stride
  $raw = New-Object byte[] ($stride * $size)
  [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $raw, 0, $raw.Length)
  $bmp.UnlockBits($data)
  $bmp.Dispose()

  # XOR bitmap: BGRA, bottom-up.
  $xor = New-Object byte[] ($size * $size * 4)
  for ($y = 0; $y -lt $size; $y++) {
    $srcRow = ($size - 1 - $y) * $stride
    $dstRow = $y * $size * 4
    [Array]::Copy($raw, $srcRow, $xor, $dstRow, $size * 4)
  }

  # AND mask: 1bpp, rows padded to 4 bytes, all zero (alpha carries the shape).
  $maskStride = [int]([Math]::Ceiling($size / 32.0) * 4)
  $and = New-Object byte[] ($maskStride * $size)

  $header = New-Object byte[] 40
  [BitConverter]::GetBytes([int]40).CopyTo($header, 0)
  [BitConverter]::GetBytes([int]$size).CopyTo($header, 4)
  [BitConverter]::GetBytes([int]($size * 2)).CopyTo($header, 8)
  [BitConverter]::GetBytes([int16]1).CopyTo($header, 12)
  [BitConverter]::GetBytes([int16]32).CopyTo($header, 14)
  [BitConverter]::GetBytes([int]0).CopyTo($header, 16)
  [BitConverter]::GetBytes([int]($xor.Length + $and.Length)).CopyTo($header, 20)

  $bytes = New-Object byte[] ($header.Length + $xor.Length + $and.Length)
  $header.CopyTo($bytes, 0)
  $xor.CopyTo($bytes, $header.Length)
  $and.CopyTo($bytes, $header.Length + $xor.Length)
  $frames += , @{ Size = $size; Bytes = $bytes }
}

$src.Dispose()

$out = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.BinaryWriter($out)
$writer.Write([int16]0)
$writer.Write([int16]1)
$writer.Write([int16]$frames.Count)

$offset = 6 + 16 * $frames.Count
foreach ($frame in $frames) {
  $size = $frame.Size
  $writer.Write([byte]$(if ($size -ge 256) { 0 } else { $size }))
  $writer.Write([byte]$(if ($size -ge 256) { 0 } else { $size }))
  $writer.Write([byte]0)
  $writer.Write([byte]0)
  $writer.Write([int16]1)
  $writer.Write([int16]32)
  $writer.Write([int]$frame.Bytes.Length)
  $writer.Write([int]$offset)
  $offset += $frame.Bytes.Length
}
foreach ($frame in $frames) { $writer.Write($frame.Bytes) }
$writer.Flush()
$ico = $out.ToArray()
$writer.Dispose()

foreach ($target in $targets) {
  [System.IO.File]::WriteAllBytes($target, $ico)
  Write-Output ("WROTE " + $target + " bytes=" + $ico.Length)
}

# Verify straight from the file: read each DIB frame and sample the chip.
$verify = [System.IO.File]::ReadAllBytes($targets[0])
$count = [BitConverter]::ToUInt16($verify, 4)
for ($i = 0; $i -lt $count; $i++) {
  $entry = 6 + 16 * $i
  $w = $verify[$entry]; if ($w -eq 0) { $w = 256 }
  $len = [BitConverter]::ToInt32($verify, $entry + 8)
  $start = [BitConverter]::ToInt32($verify, $entry + 12)
  $stride = $w * 4
  $chipX = [int]($w * 0.03) + [int]($w * 0.52 / 2)
  $chipY = $w - [int]($w * 0.03) - [int]($w * 0.26 / 2)
  $row = $w - 1 - $chipY
  $px = $start + 40 + $row * $stride + $chipX * 4
  $b = $verify[$px]; $gch = $verify[$px + 1]; $r = $verify[$px + 2]; $a = $verify[$px + 3]
  Write-Output ("  frame ${w}px chip=ARGB($a,$r,$gch,$b)")
}
