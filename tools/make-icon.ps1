Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase

# lucide "languages" path on a 24x24 canvas
$languagesPath = "M 5 8 L 11 14 M 4 14 L 10 8 L 12 5 M 2 5 L 14 5 M 7 2 L 8 2 M 22 22 L 17 12 L 12 22 M 14 18 L 20 18"

$red = [System.Windows.Media.Color]::FromRgb(228, 87, 78)
$redBrush = New-Object System.Windows.Media.SolidColorBrush -ArgumentList $red

function Render-Png([int]$size, [string]$outPath) {
    $visual = New-Object System.Windows.Media.DrawingVisual
    $dc = $visual.RenderOpen()

    # red circle background
    $center = New-Object System.Windows.Point -ArgumentList ($size / 2.0), ($size / 2.0)
    $dc.DrawEllipse($redBrush, $null, $center, ($size / 2.0), ($size / 2.0))

    # white stroked icon at 58% of the canvas
    $geo = [System.Windows.Media.Geometry]::Parse($languagesPath)
    $scale = ($size * 0.58) / 24.0
    $offset = ($size - 24 * $scale) / 2.0

    $tg = New-Object System.Windows.Media.TransformGroup
    [void]$tg.Children.Add((New-Object System.Windows.Media.ScaleTransform -ArgumentList $scale, $scale))
    [void]$tg.Children.Add((New-Object System.Windows.Media.TranslateTransform -ArgumentList $offset, $offset))

    # thickness is in the 24x24 coordinate space; PushTransform scales it later
    $pen = New-Object System.Windows.Media.Pen -ArgumentList ([System.Windows.Media.Brushes]::White), 1.8
    $pen.StartLineCap = [System.Windows.Media.PenLineCap]::Round
    $pen.EndLineCap = [System.Windows.Media.PenLineCap]::Round
    $pen.LineJoin = [System.Windows.Media.PenLineJoin]::Round

    $dc.PushTransform($tg)
    $dc.DrawGeometry($null, $pen, $geo)
    $dc.Pop()
    $dc.Close()

    $rtb = New-Object System.Windows.Media.Imaging.RenderTargetBitmap -ArgumentList $size, $size, 96, 96, ([System.Windows.Media.PixelFormats]::Pbgra32)
    $rtb.Render($visual)

    $enc = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $enc.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($rtb))
    $fs = [System.IO.File]::Create($outPath)
    $enc.Save($fs)
    $fs.Close()
}

$sizes = @(16, 24, 32, 48, 64, 256)
$root = Split-Path -Parent (Split-Path -Parent $PSCommandPath)
$tmpDir = Join-Path $root "tools\icon-png"
New-Item -ItemType Directory -Force $tmpDir | Out-Null

$pngPaths = @()
foreach ($s in $sizes) {
    $p = Join-Path $tmpDir "$s.png"
    Render-Png $s $p
    $pngPaths += $p
    Write-Output ("render {0}px -> {1} bytes" -f $s, (Get-Item $p).Length)
}

$icoPath = Join-Path $root "Assets\app.ico"
$fileStream = [System.IO.File]::Create($icoPath)
$writer = New-Object System.IO.BinaryWriter -ArgumentList $fileStream

$writer.Write([UInt16]0)
$writer.Write([UInt16]1)
$writer.Write([UInt16]$pngPaths.Count)

$offset = 6 + 16 * $pngPaths.Count
$blobs = @()
foreach ($p in $pngPaths) { $blobs += ,([System.IO.File]::ReadAllBytes($p)) }

for ($i = 0; $i -lt $pngPaths.Count; $i++) {
    $data = $blobs[$i]
    $s = $sizes[$i]
    $dim = if ($s -ge 256) { 0 } else { $s }
    $writer.Write([Byte]$dim)
    $writer.Write([Byte]$dim)
    $writer.Write([Byte]0)
    $writer.Write([Byte]0)
    $writer.Write([UInt16]1)
    $writer.Write([UInt16]32)
    $writer.Write([UInt32]$data.Length)
    $writer.Write([UInt32]$offset)
    $offset += $data.Length
}

foreach ($data in $blobs) { $writer.Write($data) }
$writer.Close()
$fileStream.Close()

Write-Output ("ICO written: {0} bytes" -f (Get-Item $icoPath).Length)
