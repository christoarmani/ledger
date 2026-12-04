# Builds windows\Ledger\Assets\Ledger.ico from Ledger-Glyph.svg on Windows (make-icon.swift does the same on a Mac).
# Edge draws the SVG once at 1024 px on a clear background; each icon size is scaled down from that.
#   powershell -File windows\tools\make-icon.ps1
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing
$assets = Resolve-Path "$PSScriptRoot\..\Ledger\Assets"
$edge = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"
$work = Join-Path ([IO.Path]::GetTempPath()) "ledger-icon"
New-Item -ItemType Directory -Force $work | Out-Null
$big = Join-Path $work "1024.png"
Remove-Item $big -ErrorAction SilentlyContinue
$svg = ([Uri](Join-Path $assets "Ledger-Glyph.svg")).AbsoluteUri
Start-Process $edge -Wait -WindowStyle Hidden -ArgumentList "--headless", "--disable-gpu", "--hide-scrollbars",
    "--user-data-dir=`"$work\profile`"", "--default-background-color=00000000", "--window-size=1024,1024", "--screenshot=`"$big`"", $svg
if (-not (Test-Path $big)) { throw "Edge didn't draw the SVG" }

# The sizes Windows asks for: title bar, taskbar, Start, Explorer views.
$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$src = [Drawing.Image]::FromFile($big)
$pngs = foreach ($px in $sizes) {
    $bmp = New-Object Drawing.Bitmap $px, $px, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = "HighQualityBicubic"; $g.PixelOffsetMode = "HighQuality"; $g.CompositingQuality = "HighQuality"
    $g.DrawImage($src, 0, 0, $px, $px)
    $g.Dispose()
    $ms = New-Object IO.MemoryStream
    $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    , $ms.ToArray()
}
$src.Dispose()

# ICO: a 6-byte header, a 16-byte entry per size, then the PNGs.
$ico = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter $ico
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $px = $sizes[$i] % 256 # 256 is written as 0
    $w.Write([byte]$px); $w.Write([byte]$px); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
[IO.File]::WriteAllBytes((Join-Path $assets "Ledger.ico"), $ico.ToArray())
"wrote Ledger.ico with $($sizes.Count) sizes"
