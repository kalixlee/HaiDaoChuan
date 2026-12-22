$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$icons = foreach ($size in 16, 24, 32, 48, 64, 128, 256) {
    $canvas = [Drawing.Bitmap]::new($size, $size)
    $g = [Drawing.Graphics]::FromImage($canvas)
    $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.ScaleTransform($size / 256.0, $size / 256.0)
    $shape = [Drawing.Drawing2D.GraphicsPath]::new()
    $shape.AddArc(6, 6, 106, 106, 180, 90)
    $shape.AddArc(144, 6, 106, 106, 270, 90)
    $shape.AddArc(144, 144, 106, 106, 0, 90)
    $shape.AddArc(6, 144, 106, 106, 90, 90)
    $shape.CloseFigure()
    $field = [Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Point]::new(0, 0),
        [Drawing.Point]::new(170, 256), [Drawing.Color]::FromArgb(17, 188, 160), [Drawing.Color]::FromArgb(0, 118, 111))
    $g.FillPath($field, $shape)
    function Facet([string]$fill, [int[]]$coords) {
        $brush = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml($fill))
        $points = for ($i = 0; $i -lt $coords.Count; $i += 2) {
            [Drawing.PointF]::new($coords[$i], $coords[$i+1])
        }
        $g.FillPolygon($brush, [Drawing.PointF[]]$points)
        $brush.Dispose()
    }
    Facet '#7DEADD' @(97, 146, 204, 59, 113, 196)
    Facet '#FFFFFF' @(37, 123, 211, 49, 97, 147)
    Facet '#FFFFFF' @(112, 157, 211, 49, 168, 207)
    $stream = [IO.MemoryStream]::new()
    $canvas.Save($stream, [Drawing.Imaging.ImageFormat]::Png)
    [PSCustomObject]@{ Size = $size % 256; Data = $stream.ToArray() }
    $stream.Dispose()
    $field.Dispose()
    $shape.Dispose()
    $g.Dispose()
    $canvas.Dispose()
}
$file = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PSScriptRoot '..\src\Assets\App.ico')))
try {
    $file.Write([uint16]0)
    $file.Write([uint16]1)
    $file.Write([uint16]$icons.Count)
    $offset = 6 + 16 * $icons.Count
    foreach ($icon in $icons) {
        $file.Write([byte]$icon.Size)
        $file.Write([byte]$icon.Size)
        $file.Write([uint16]0)
        $file.Write([uint16]1)
        $file.Write([uint16]32)
        $file.Write([int]$icon.Data.Length)
        $file.Write([int]$offset)
        $offset += $icon.Data.Length
    }
    foreach ($icon in $icons) { $file.Write([byte[]]$icon.Data) }
} finally { $file.Dispose() }
