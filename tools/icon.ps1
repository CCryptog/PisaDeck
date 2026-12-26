# Render the path-only brand SVG with Windows Presentation Foundation.
using namespace System.Windows.Media
using namespace System.Windows.Media.Imaging
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore
$assets = Join-Path $PSScriptRoot '../PisaDeck/Assets'
[xml]$svg = Get-Content -Raw -LiteralPath (Join-Path $assets 'PisaDeck.svg')
$sizes = 16,20,24,32,40,48,64,96,128,256
$frames = foreach ($size in $sizes) {
    $visual = [DrawingVisual]::new()
    $drawing = $visual.RenderOpen()
    $scale = $size * 4 / 128
    $drawing.PushTransform([ScaleTransform]::new($scale,$scale))
    foreach ($path in $svg.svg.path) {
        $shape = [Geometry]::Parse($path.d)
        $color = [SolidColorBrush]::new([ColorConverter]::ConvertFromString($path.fill))
        $drawing.DrawGeometry($color,$null,$shape)
    }
    $drawing.Close()
    $render = [RenderTargetBitmap]::new($size*4,$size*4,96,96,[PixelFormats]::Pbgra32)
    $render.Render($visual)
    $bitmap = [TransformedBitmap]::new($render,[ScaleTransform]::new(0.25,0.25))
    $encoder = [PngBitmapEncoder]::new()
    $encoder.Frames.Add([BitmapFrame]::Create($bitmap))
    $buffer = [IO.MemoryStream]::new()
    $encoder.Save($buffer)
    if ($size -eq 256) { [IO.File]::WriteAllBytes((Join-Path $assets 'PisaDeck.png'),$buffer.ToArray()) }
    [pscustomobject]@{Size=$size; Bytes=$buffer.ToArray()}
    $buffer.Dispose()
}
$writer = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $assets 'PisaDeck.ico')))
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$frames.Count)
    $offset = 6 + 16 * $frames.Count
    foreach ($frame in $frames) {
        $writer.Write([byte]($frame.Size % 256))
        $writer.Write([byte]($frame.Size % 256))
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([int]$frame.Bytes.Length)
        $writer.Write([int]$offset)
        $offset += $frame.Bytes.Length
    }
    foreach ($frame in $frames) { $writer.Write($frame.Bytes) }
} finally { $writer.Dispose() }
