Add-Type -AssemblyName System.Drawing

$ErrorActionPreference = 'Stop'

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$appDir = "M:\ProPlayer\src\ProPlayer"
$iconsDir = Join-Path $appDir "icons"
$buildDir = "M:\ProPlayer\build"

New-Item -ItemType Directory -Path $iconsDir -Force | Out-Null
New-Item -ItemType Directory -Path $buildDir -Force | Out-Null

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

function Draw-BaseTile([System.Drawing.Graphics]$g) {
    $rect = New-RoundedRect 8 8 240 240 54
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF(0, 6)),
        (New-Object System.Drawing.PointF(0, 250)),
        [System.Drawing.Color]::FromArgb(255, 24, 27, 36),   # #181B24
        [System.Drawing.Color]::FromArgb(255, 12, 14, 19))   # #0C0E13
    $g.FillPath($bg, $rect)
    $bg.Dispose()
    $rect.Dispose()
}

function Draw-RoundedPlay([System.Drawing.Graphics]$g, [float]$cx, [float]$cy, [float]$sizeScale, [float]$cornerWidth, [System.Drawing.Color]$color) {
    $pts = @(
        (New-Object System.Drawing.PointF(($cx - 26.0 * $sizeScale), ($cy - 46.0 * $sizeScale))),
        (New-Object System.Drawing.PointF(($cx + 50.0 * $sizeScale), $cy)),
        (New-Object System.Drawing.PointF(($cx - 26.0 * $sizeScale), ($cy + 46.0 * $sizeScale)))
    )
    $tri = New-Object System.Drawing.Drawing2D.GraphicsPath
    $tri.AddPolygon($pts)

    $brush = New-Object System.Drawing.SolidBrush($color)
    $pen = New-Object System.Drawing.Pen($color, $cornerWidth)
    $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round

    $g.FillPath($brush, $tri)
    $g.DrawPath($pen, $tri)

    $pen.Dispose()
    $brush.Dispose()
    $tri.Dispose()
}

function Draw-GlyphApp([System.Drawing.Graphics]$g) {
    $white = [System.Drawing.Color]::FromArgb(255, 244, 246, 250) # #F4F6FA
    Draw-RoundedPlay $g 128.0 128.0 1.0 24.0 $white
}

function Draw-GlyphAudio([System.Drawing.Graphics]$g) {
    $white = [System.Drawing.Color]::FromArgb(255, 244, 246, 250) # #F4F6FA
    $brush = New-Object System.Drawing.SolidBrush($white)

    # Tilted oval notehead (-20 deg), single eighth note.
    $state = $g.Save()
    $g.TranslateTransform(102.0, 174.0)
    $g.RotateTransform(-20.0)
    $g.FillEllipse($brush, -30.0, -21.0, 60.0, 42.0)
    $g.Restore($state)

    # Vertical stem rising from right side of notehead.
    $stem = New-RoundedRect 116.0 58.0 16.0 112.0 7.0
    $g.FillPath($brush, $stem)
    $stem.Dispose()

    # Graceful curved single flag sweeping down-right from stem top.
    $flag = New-Object System.Drawing.Drawing2D.GraphicsPath
    $flag.AddBezier(
        (New-Object System.Drawing.PointF(124.0, 58.0)),
        (New-Object System.Drawing.PointF(132.0, 82.0)),
        (New-Object System.Drawing.PointF(190.0, 84.0)),
        (New-Object System.Drawing.PointF(180.0, 134.0)))
    $flag.AddBezier(
        (New-Object System.Drawing.PointF(180.0, 134.0)),
        (New-Object System.Drawing.PointF(176.0, 149.0)),
        (New-Object System.Drawing.PointF(169.0, 158.0)),
        (New-Object System.Drawing.PointF(161.0, 163.0)))
    $flag.AddBezier(
        (New-Object System.Drawing.PointF(161.0, 163.0)),
        (New-Object System.Drawing.PointF(166.0, 143.0)),
        (New-Object System.Drawing.PointF(165.0, 122.0)),
        (New-Object System.Drawing.PointF(153.0, 108.0)))
    $flag.AddBezier(
        (New-Object System.Drawing.PointF(153.0, 108.0)),
        (New-Object System.Drawing.PointF(145.0, 99.0)),
        (New-Object System.Drawing.PointF(136.0, 95.0)),
        (New-Object System.Drawing.PointF(124.0, 93.0)))
    $flag.CloseFigure()
    $g.FillPath($brush, $flag)
    $flag.Dispose()

    $brush.Dispose()
}

function Draw-GlyphVideo([System.Drawing.Graphics]$g) {
    $white = [System.Drawing.Color]::FromArgb(255, 244, 246, 250)   # #F4F6FA
    $frameColor = [System.Drawing.Color]::FromArgb(200, 212, 220, 232)
    $sprocketColor = [System.Drawing.Color]::FromArgb(190, 200, 210, 224)

    # Outer cinema frame.
    $frameRect = New-RoundedRect 46.0 64.0 164.0 128.0 20.0
    $framePen = New-Object System.Drawing.Pen($frameColor, 10.0)
    $g.DrawPath($framePen, $frameRect)
    $framePen.Dispose()
    $frameRect.Dispose()

    # Subtle vertical divider rails for film sprockets.
    $railPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(100, 200, 210, 224), 4.0)
    $g.DrawLine($railPen, 76.0, 68.0, 76.0, 188.0)
    $g.DrawLine($railPen, 180.0, 68.0, 180.0, 188.0)
    $railPen.Dispose()

    # Sprocket marks on left and right rails (3 each).
    $sprocketBrush = New-Object System.Drawing.SolidBrush($sprocketColor)
    foreach ($sy in @(86.0, 121.0, 156.0)) {
        $sl = New-RoundedRect 55.0 $sy 13.0 14.0 3.0
        $sr = New-RoundedRect 188.0 $sy 13.0 14.0 3.0
        $g.FillPath($sprocketBrush, $sl)
        $g.FillPath($sprocketBrush, $sr)
        $sl.Dispose()
        $sr.Dispose()
    }
    $sprocketBrush.Dispose()

    # Centered rounded Play triangle inside the frame.
    Draw-RoundedPlay $g 127.0 128.0 0.60 15.0 $white
}

function Draw-GlyphRaw([System.Drawing.Graphics]$g) {
    $white = [System.Drawing.Color]::FromArgb(255, 244, 246, 250) # #F4F6FA
    $gold = [System.Drawing.Color]::FromArgb(255, 240, 174, 62)   # #F0AE3E

    # Subtle elevated pill badge behind RAW label.
    $pillBg = New-RoundedRect 32.0 72.0 192.0 112.0 26.0
    $pillBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 32, 37, 49))
    $g.FillPath($pillBrush, $pillBg)
    $pillBrush.Dispose()
    $pillBg.Dispose()

    # Bold RAW typography centered using actual glyph bounds.
    $fontFamily = $null
    foreach ($name in @('Segoe UI', 'Bahnschrift', 'Arial')) {
        try {
            $fontFamily = New-Object System.Drawing.FontFamily($name)
            break
        } catch { }
    }
    if (-not $fontFamily) {
        $fontFamily = [System.Drawing.FontFamily]::GenericSansSerif
    }

    $textPath = New-Object System.Drawing.Drawing2D.GraphicsPath
    $sf = New-Object System.Drawing.StringFormat([System.Drawing.StringFormat]::GenericTypographic)
    $textPath.AddString("RAW", $fontFamily, [int][System.Drawing.FontStyle]::Bold, 62.0, (New-Object System.Drawing.PointF(0, 0)), $sf)

    $bounds = $textPath.GetBounds()
    $dx = 128.0 - ($bounds.X + $bounds.Width * 0.5)
    $dy = 117.0 - ($bounds.Y + $bounds.Height * 0.5)
    $mat = New-Object System.Drawing.Drawing2D.Matrix
    $mat.Translate($dx, $dy)
    $textPath.Transform($mat)
    $mat.Dispose()

    $whiteBrush = New-Object System.Drawing.SolidBrush($white)
    $g.FillPath($whiteBrush, $textPath)
    $whiteBrush.Dispose()
    $textPath.Dispose()
    $sf.Dispose()
    $fontFamily.Dispose()

    # Clean amber/gold accent bar underneath RAW.
    $bar = New-RoundedRect 70.0 156.0 116.0 9.0 4.5
    $goldBrush = New-Object System.Drawing.SolidBrush($gold)
    $g.FillPath($goldBrush, $bar)
    $goldBrush.Dispose()
    $bar.Dispose()
}

function Draw-GlyphPhoto([System.Drawing.Graphics]$g) {
    $white = [System.Drawing.Color]::FromArgb(255, 244, 246, 250)     # #F4F6FA
    $backRidge = [System.Drawing.Color]::FromArgb(165, 210, 218, 230) # subtle depth

    # Clip interior shapes to rounded frame interior (underlaps stroke cleanly).
    $innerClip = New-RoundedRect 52.0 64.0 152.0 128.0 22.0
    $state = $g.Save()
    $g.SetClip($innerClip)

    # Sun dot in upper-left.
    $sunBrush = New-Object System.Drawing.SolidBrush($white)
    $g.FillEllipse($sunBrush, 80.0, 86.0, 28.0, 28.0)

    # Back smaller mountain ridge (left-rear).
    $backMtn = New-Object System.Drawing.Drawing2D.GraphicsPath
    $backMtn.AddPolygon(@(
        (New-Object System.Drawing.PointF(44.0, 198.0)),
        (New-Object System.Drawing.PointF(108.0, 134.0)),
        (New-Object System.Drawing.PointF(166.0, 198.0))
    ))
    $backBrush = New-Object System.Drawing.SolidBrush($backRidge)
    $g.FillPath($backBrush, $backMtn)
    $backBrush.Dispose()
    $backMtn.Dispose()

    # Front main mountain peak (crisp white).
    $frontMtn = New-Object System.Drawing.Drawing2D.GraphicsPath
    $frontMtn.AddPolygon(@(
        (New-Object System.Drawing.PointF(90.0, 198.0)),
        (New-Object System.Drawing.PointF(152.0, 118.0)),
        (New-Object System.Drawing.PointF(214.0, 198.0))
    ))
    $g.FillPath($sunBrush, $frontMtn)
    $frontMtn.Dispose()

    $sunBrush.Dispose()
    $g.Restore($state)
    $innerClip.Dispose()

    # Clean rounded photo frame.
    $frame = New-RoundedRect 52.0 64.0 152.0 128.0 22.0
    $pen = New-Object System.Drawing.Pen($white, 12.0)
    $g.DrawPath($pen, $frame)
    $pen.Dispose()
    $frame.Dispose()
}

function Render-IconFrame([scriptblock]$drawGlyph, [int]$px) {
    $bmp = New-Object System.Drawing.Bitmap($px, $px, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $scale = [float]$px / 256.0
    $g.ScaleTransform($scale, $scale)

    Draw-BaseTile $g
    & $drawGlyph $g

    $g.Dispose()
    return $bmp
}

function Write-MultiSizeIco([string]$icoPath, [string]$previewPngPath, [scriptblock]$drawGlyph) {
    $pngList = New-Object System.Collections.Generic.List[byte[]]

    foreach ($sz in $sizes) {
        $bmp = Render-IconFrame $drawGlyph $sz
        if ($sz -eq 256) {
            $bmp.Save($previewPngPath, [System.Drawing.Imaging.ImageFormat]::Png)
        }
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $pngList.Add($ms.ToArray())
        $ms.Dispose()
        $bmp.Dispose()
    }

    $ico = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter($ico)
    $bw.Write([UInt16]0)                 # reserved
    $bw.Write([UInt16]1)                 # type: icon
    $bw.Write([UInt16]$sizes.Count)      # image count

    $offset = 6 + (16 * $sizes.Count)
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $sz = $sizes[$i]
        $bytes = $pngList[$i]
        $dim = if ($sz -ge 256) { [byte]0 } else { [byte]$sz }
        $bw.Write($dim)                  # width
        $bw.Write($dim)                  # height
        $bw.Write([byte]0)               # color count
        $bw.Write([byte]0)               # reserved
        $bw.Write([UInt16]1)             # color planes
        $bw.Write([UInt16]32)            # bits per pixel
        $bw.Write([UInt32]$bytes.Length) # bytes in resource
        $bw.Write([UInt32]$offset)       # offset from start of file
        $offset += $bytes.Length
    }

    foreach ($bytes in $pngList) {
        $bw.Write($bytes)
    }
    $bw.Flush()

    [System.IO.File]::WriteAllBytes($icoPath, $ico.ToArray())
    $bw.Dispose()
    $ico.Dispose()
    Write-Output "written: $icoPath ($((Get-Item $icoPath).Length) bytes, $($sizes.Count) frames)"
}

Write-MultiSizeIco (Join-Path $appDir "app.ico")             (Join-Path $buildDir "icon_app_256.png")        { param($g) Draw-GlyphApp $g }
Copy-Item -Path (Join-Path $buildDir "icon_app_256.png") -Destination (Join-Path $buildDir "icon.png") -Force

Write-MultiSizeIco (Join-Path $iconsDir "file_audio.ico")    (Join-Path $buildDir "icon_file_audio_256.png") { param($g) Draw-GlyphAudio $g }
Write-MultiSizeIco (Join-Path $iconsDir "file_video.ico")    (Join-Path $buildDir "icon_file_video_256.png") { param($g) Draw-GlyphVideo $g }
Write-MultiSizeIco (Join-Path $iconsDir "file_raw.ico")      (Join-Path $buildDir "icon_file_raw_256.png")   { param($g) Draw-GlyphRaw $g }
Write-MultiSizeIco (Join-Path $iconsDir "file_photo.ico")    (Join-Path $buildDir "icon_file_photo_256.png") { param($g) Draw-GlyphPhoto $g }
