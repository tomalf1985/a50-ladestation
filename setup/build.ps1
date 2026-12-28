# Baut dist\A50-Ladestation-Setup.exe mit dem C#-Compiler, der in Windows enthalten ist.
$ErrorActionPreference = 'Stop'
$dist = Join-Path (Split-Path $PSScriptRoot) 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$ico = Join-Path $dist 'app.ico'
$exe = Join-Path $dist 'A50-Ladestation-Setup.exe'

# Symbol zeichnen: weisser Kopfhoerer auf blauem Grund, als ICO mit PNG-Bildern
Add-Type -AssemblyName System.Drawing
$images = foreach ($size in 16, 32, 48, 256) {
    $bmp = New-Object Drawing.Bitmap $size, $size
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAlias'
    $g.FillEllipse((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(0, 90, 220))), 0, 0, $size - 1, $size - 1)
    $font = New-Object Drawing.Font 'Segoe MDL2 Assets', ([single]($size * 0.58)), ([Drawing.FontStyle]::Regular), ([Drawing.GraphicsUnit]::Pixel)
    $format = New-Object Drawing.StringFormat; $format.Alignment = 'Center'; $format.LineAlignment = 'Center'
    $g.DrawString([string][char]0xE7F6, $font, [Drawing.Brushes]::White, (New-Object Drawing.RectangleF 0, 0, $size, $size), $format)
    $stream = New-Object IO.MemoryStream
    $bmp.Save($stream, [Drawing.Imaging.ImageFormat]::Png)
    , $stream.ToArray()
}
$out = New-Object IO.BinaryWriter ([IO.File]::Create($ico))
$out.Write([uint16]0); $out.Write([uint16]1); $out.Write([uint16]4)
$offset = 6 + 16 * 4; $i = 0
foreach ($size in 16, 32, 48, 0) {
    $out.Write([byte]$size); $out.Write([byte]$size); $out.Write([uint16]0); $out.Write([uint16]1); $out.Write([uint16]32)
    $out.Write([uint32]$images[$i].Length); $out.Write([uint32]$offset)
    $offset += $images[$i].Length; $i++
}
foreach ($image in $images) { $out.Write([byte[]]$image) }
$out.Close()

$csc = "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:winexe /optimize+ /warn:3 /codepage:65001 "/out:$exe" "/win32icon:$ico" "/win32manifest:$PSScriptRoot\app.manifest" `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll "$PSScriptRoot\*.cs"
if ($LASTEXITCODE) { throw 'Bauen fehlgeschlagen' }
Remove-Item $ico
Get-Item $exe | Select-Object Name, Length
