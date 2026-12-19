param([Parameter(Mandatory = $true)][string]$Path)
# Generates app.ico (keyboard glyph, PNG-in-ICO, multiple sizes)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-IconPng([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $size / 32.0

    $x = 1 * $s; $y = 7 * $s; $w = 30 * $s; $h = 19 * $s; $d = 8 * $s
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $p.AddArc([single]$x, [single]$y, [single]$d, [single]$d, 180, 90)
    $p.AddArc([single]($x + $w - $d), [single]$y, [single]$d, [single]$d, 270, 90)
    $p.AddArc([single]($x + $w - $d), [single]($y + $h - $d), [single]$d, [single]$d, 0, 90)
    $p.AddArc([single]$x, [single]($y + $h - $d), [single]$d, [single]$d, 90, 90)
    $p.CloseFigure()
    $body = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 47, 111, 222))
    $g.FillPath($body, $p)

    $white = [System.Drawing.Brushes]::White
    for ($row = 0; $row -lt 2; $row++) {
        for ($col = 0; $col -lt 7; $col++) {
            $g.FillRectangle($white, [single]((4 + $col * 3.6) * $s), [single]((10.5 + $row * 4.2) * $s), [single](2.6 * $s), [single](2.8 * $s))
        }
    }
    $g.FillRectangle($white, [single](9 * $s), [single](19.4 * $s), [single](14 * $s), [single](2.8 * $s))

    $g.Dispose(); $body.Dispose(); $p.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return , $ms.ToArray()
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$pngs = New-Object System.Collections.ArrayList
foreach ($sz in $sizes) { [void]$pngs.Add((New-IconPng $sz)) }

$fs = [System.IO.File]::Create($Path)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $len = $pngs[$i].Length
    $dim = if ($sz -ge 256) { 0 } else { $sz }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$len); $bw.Write([UInt32]$offset)
    $offset += $len
}
foreach ($png in $pngs) { $bw.Write([byte[]]$png) }
$bw.Close()
Write-Output "Icon written: $Path"
