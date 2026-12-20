# Builds a Windows .ico with uncompressed 32bpp DIB frames from a PNG source.
# System.Drawing cannot decode PNG-compressed ICO frames correctly, so the
# window and tray icon would render as garbage; DIB frames work everywhere.
Add-Type -AssemblyName System.Drawing

$source = (Join-Path (Split-Path $PSScriptRoot -Parent) 'MinuAI-Logo\MinuAI-symbol.png')
$target = (Join-Path (Split-Path $PSScriptRoot -Parent) 'src\MinuAI.Desktop\Assets\MinuAI.ico')
$sizes = @(16, 24, 32, 48, 64, 128, 256)

New-Item -ItemType Directory -Force (Split-Path -Parent $target) | Out-Null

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

    # AND mask: 1bpp, rows padded to 4 bytes, all zero (alpha channel is used).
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
[System.IO.File]::WriteAllBytes($target, $out.ToArray())
$writer.Dispose()

Write-Output ("WROTE " + $target + " bytes=" + (Get-Item $target).Length)
foreach ($size in $sizes) {
    $icon = New-Object System.Drawing.Icon($target, $size, $size)
    $bmp = $icon.ToBitmap()
    $center = $bmp.GetPixel([int]($size / 2), [int]($size / 2))
    Write-Output ("  frame $size -> " + $bmp.Width + "x" + $bmp.Height + " center=" + $center.ToString())
    $bmp.Dispose()
    $icon.Dispose()
}
