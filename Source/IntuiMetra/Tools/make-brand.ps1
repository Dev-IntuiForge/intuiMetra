# Makes the web and Central sizes of the IntuiMetra logo and mark from the masters in
# C:\Repositories\IntuiForge\Images. Trims to the visible edges, keeps transparency.
# .\Tools\make-brand.ps1 -Src C:\Repositories\IntuiForge\Images -WebOut IntuiMetra.Server\wwwroot\img -IcoOut IntuiMetra.Central\intuimetra.ico
param([string]$Src, [string]$WebOut, [string]$IcoOut)
Add-Type -AssemblyName System.Drawing

function Get-Bounds([System.Drawing.Bitmap]$b, [int]$minAlpha) {
    $l = $b.Width; $t = $b.Height; $r = 0; $bt = 0
    $data = $b.LockBits([System.Drawing.Rectangle]::new(0, 0, $b.Width, $b.Height), 'ReadOnly', 'Format32bppArgb')
    $bytes = New-Object byte[] ($data.Stride * $b.Height)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $bytes, 0, $bytes.Length)
    $b.UnlockBits($data)
    for ($y = 0; $y -lt $b.Height; $y += 2) {
        $row = $y * $data.Stride
        for ($x = 0; $x -lt $b.Width; $x += 2) {
            if ($bytes[$row + $x * 4 + 3] -ge $minAlpha) {
                if ($x -lt $l) { $l = $x }; if ($x -gt $r) { $r = $x }
                if ($y -lt $t) { $t = $y }; if ($y -gt $bt) { $bt = $y }
            }
        }
    }
    [System.Drawing.Rectangle]::new($l, $t, $r - $l + 2, $bt - $t + 2)
}

function Save-Scaled([System.Drawing.Bitmap]$b, [System.Drawing.Rectangle]$crop, [int]$w, [int]$h, [string]$path, [bool]$square) {
    $out = New-Object System.Drawing.Bitmap $w, $h, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($out)
    $g.InterpolationMode = 'HighQualityBicubic'; $g.SmoothingMode = 'HighQuality'; $g.PixelOffsetMode = 'HighQuality'; $g.CompositingQuality = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    $scale = [Math]::Min($w / $crop.Width, $h / $crop.Height)
    $dw = $crop.Width * $scale; $dh = $crop.Height * $scale
    $g.DrawImage($b, [System.Drawing.RectangleF]::new(($w - $dw) / 2, ($h - $dh) / 2, $dw, $dh), [System.Drawing.RectangleF]$crop, 'Pixel')
    $g.Dispose()
    if ($path) { $out.Save($path, [System.Drawing.Imaging.ImageFormat]::Png) }
    $out
}

function Save-Ico([System.Drawing.Bitmap[]]$images, [string]$path) {
    $pngs = $images | ForEach-Object { $ms = New-Object System.IO.MemoryStream; $_.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); , $ms.ToArray() }
    $fs = [System.IO.File]::Create($path); $bw = New-Object System.IO.BinaryWriter $fs
    $bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$images.Count)
    $offset = 6 + 16 * $images.Count
    for ($i = 0; $i -lt $images.Count; $i++) {
        $s = $images[$i].Width
        $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s }))); $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
        $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([uint16]1); $bw.Write([uint16]32)
        $bw.Write([uint32]$pngs[$i].Length); $bw.Write([uint32]$offset); $offset += $pngs[$i].Length
    }
    foreach ($p in $pngs) { $bw.Write($p) }
    $bw.Close()
}

New-Item -ItemType Directory -Force $WebOut | Out-Null
$logo = [System.Drawing.Bitmap]::FromFile((Join-Path $Src 'IntuiMetra logo transparent.png'))
$mark = [System.Drawing.Bitmap]::FromFile((Join-Path $Src 'IntuiMetra transparent, graphic only.png'))
$lb = Get-Bounds $logo 40; $mb = Get-Bounds $mark 40
"logo bounds $lb; mark bounds $mb"

$lw = 720; $lh = [int]($lb.Height * $lw / $lb.Width)
(Save-Scaled $logo $lb $lw $lh (Join-Path $WebOut 'intuimetra-logo.png') $false).Dispose()
$mw = 96; $mh = [int]($mb.Height * $mw / $mb.Width)
(Save-Scaled $mark $mb $mw $mh (Join-Path $WebOut 'intuimetra-mark.png') $false).Dispose()
(Save-Scaled $mark $mb 180 180 (Join-Path $WebOut 'apple-touch-icon.png') $true).Dispose()
$sizes = 16, 32, 48, 256
$icons = $sizes | ForEach-Object { Save-Scaled $mark $mb $_ $_ $null $true }
Save-Ico $icons (Join-Path $WebOut 'favicon.ico')
Save-Ico $icons $IcoOut
$icons | ForEach-Object { $_.Dispose() }
$logo.Dispose(); $mark.Dispose()
Get-ChildItem $WebOut, $IcoOut | Select-Object Name, Length | Format-Table -AutoSize | Out-String
