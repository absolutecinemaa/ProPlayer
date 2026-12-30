Add-Type -AssemblyName System.Drawing

$size = 256
$bmp = New-Object System.Drawing.Bitmap($size, $size)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([System.Drawing.Color]::Transparent)

function New-RoundedRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

$rect = New-RoundedRect 8 8 240 240 52
$bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
    (New-Object System.Drawing.Point(0, 0)),
    (New-Object System.Drawing.Point(256, 256)),
    [System.Drawing.Color]::FromArgb(255, 32, 36, 46),
    [System.Drawing.Color]::FromArgb(255, 10, 11, 14))
$g.FillPath($bg, $rect)

$border = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(40, 255, 255, 255), 3)
$g.DrawPath($border, $rect)

$tri = New-Object System.Drawing.Drawing2D.GraphicsPath
$tri.AddPolygon(@(
    (New-Object System.Drawing.PointF(96, 76)),
    (New-Object System.Drawing.PointF(184, 128)),
    (New-Object System.Drawing.PointF(96, 180))))
$fg = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
    (New-Object System.Drawing.Point(96, 76)),
    (New-Object System.Drawing.Point(184, 180)),
    [System.Drawing.Color]::FromArgb(255, 96, 205, 255),
    [System.Drawing.Color]::FromArgb(255, 140, 110, 255))
$g.FillPath($fg, $tri)
$g.Dispose()

$png = "M:\ProPlayer\build\icon.png"
$bmp.Save($png, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()

$pngBytes = [System.IO.File]::ReadAllBytes($png)
$ico = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($ico)
$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]1)
$bw.Write([byte]0)          # 256 px
$bw.Write([byte]0)          # 256 px
$bw.Write([byte]0)
$bw.Write([byte]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]32)
$bw.Write([UInt32]$pngBytes.Length)
$bw.Write([UInt32]22)
$bw.Write($pngBytes)
$bw.Flush()

[System.IO.File]::WriteAllBytes("M:\ProPlayer\src\ProPlayer\app.ico", $ico.ToArray())
$bw.Dispose(); $ico.Dispose()
"icon written: $((Get-Item 'M:\ProPlayer\src\ProPlayer\app.ico').Length) bytes"
