$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
$mark = [Windows.Markup.XamlReader]::Parse([IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Mark.xaml')))
$mark.Measure([Windows.Size]::new(96,96))
$mark.Arrange([Windows.Rect]::new(0,0,96,96))
$mark.UpdateLayout()
$sizes = 16,20,24,32,40,48,64,128,256
$writer = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PSScriptRoot 'bin\BangHe.ico')))
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    foreach ($side in $sizes) {
        $frame = [Windows.Media.Imaging.RenderTargetBitmap]::new($side,$side,$side,$side,[Windows.Media.PixelFormats]::Pbgra32)
        $frame.Render($mark)
        $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
        $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($frame))
        $buffer = [IO.MemoryStream]::new()
        $encoder.Save($buffer)
        $writer.Write([byte]($side % 256))
        $writer.Write([byte]($side % 256))
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$buffer.Length)
        $writer.Write([uint32]$offset)
        $next = $writer.BaseStream.Position
        $writer.BaseStream.Position = $offset
        $writer.Write($buffer.ToArray())
        $offset += $buffer.Length
        $writer.BaseStream.Position = $next
        $buffer.Dispose()
    }
} finally {
    $writer.Dispose()
}
