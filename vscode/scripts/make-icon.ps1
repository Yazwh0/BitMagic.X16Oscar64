# Makes icon.png (the extension's and the NuGet packages'): BitMagic's butterfly with "Oscar64" on it, as the
# BASIC extension's has "BASIC". Needs Windows (System.Drawing) and a BitMagic checkout next to this repo.
#   pwsh vscode/scripts/make-icon.ps1
Add-Type -AssemblyName System.Drawing

$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$butterfly = [System.Drawing.Image]::FromFile((Join-Path $root '..\BitMagic\BitMagic.VSC\Bitmagic.VscExtension\package\butterfly.png'))
$bmp = New-Object System.Drawing.Bitmap 128, 128, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = 'AntiAlias'
$g.InterpolationMode = 'HighQualityBicubic'
$g.DrawImage($butterfly, 0, 0, 128, 128)

# white bold text with a black outline along the bottom
$path = New-Object System.Drawing.Drawing2D.GraphicsPath
$format = New-Object System.Drawing.StringFormat
$format.Alignment = 'Center'
$path.AddString('Oscar64', (New-Object System.Drawing.FontFamily 'Arial'), [int][System.Drawing.FontStyle]::Bold, 27, (New-Object System.Drawing.RectangleF 0, 92, 128, 36), $format)
$pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::Black), 5
$pen.LineJoin = 'Round'
$g.DrawPath($pen, $path)
$g.FillPath([System.Drawing.Brushes]::White, $path)

foreach ($file in @((Join-Path $root 'icon.png'), (Join-Path $root 'vscode\icon.png'))) {
    $bmp.Save($file, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Output "Wrote $file"
}
$g.Dispose(); $bmp.Dispose(); $butterfly.Dispose()
