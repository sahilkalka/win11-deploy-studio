<#
.SYNOPSIS
    Generates a crisp multi-resolution (16, 32, 48, 256) PNG-encoded .ico file
    for Win11DeployStudio.exe.
#>
param(
    [string]$OutIcoPath = (Join-Path $PSScriptRoot "app.ico"),
    [string]$PreviewPngPath = ""
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

function New-RoundedRectPath {
    param([float]$x, [float]$y, [float]$w, [float]$h, [float]$r)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [float]($r * 2.0)
    if ($d -lt 1.0) { $d = 1.0 }
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc(([float]($x + $w - $d)), $y, $d, $d, 270, 90)
    $path.AddArc(([float]($x + $w - $d)), ([float]($y + $h - $d)), $d, $d, 0, 90)
    $path.AddArc($x, ([float]($y + $h - $d)), $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-Pt {
    param([float]$x, [float]$y)
    return (New-Object System.Drawing.PointF -ArgumentList $x, $y)
}

function Render-IconPngBytes {
    param([int]$Size, [string]$SavePngPath = "")

    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    [float]$pad = $Size * 0.06
    [float]$box = $Size - (2.0 * $pad)
    [float]$rad = $Size * 0.22
    [float]$end = $pad + $box

    # Squircle background gradient (Cobalt -> Sky Cyan)
    $bgPath = New-RoundedRectPath $pad $pad $box $box $rad
    $pStart = New-Pt $pad $pad
    $pEnd   = New-Pt $end $end
    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $pStart, $pEnd,
        [System.Drawing.Color]::FromArgb(255, 37, 99, 235),
        [System.Drawing.Color]::FromArgb(255, 6, 182, 212)
    )
    $g.FillPath($bgBrush, $bgPath)

    # Subtle glossy top highlight
    [float]$hlX = $pad + $Size * 0.02
    [float]$hlY = $pad + $Size * 0.02
    [float]$hlW = $box - $Size * 0.04
    [float]$hlH = $box * 0.48
    [float]$hlR = $rad * 0.85
    $hlPath = New-RoundedRectPath $hlX $hlY $hlW $hlH $hlR
    $hlStart = New-Pt 0 ($hlY - 1.0)
    $hlEnd   = New-Pt 0 ($hlY + $hlH + 2.0)
    $hlBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $hlStart, $hlEnd,
        [System.Drawing.Color]::FromArgb(75, 255, 255, 255),
        [System.Drawing.Color]::FromArgb(0, 255, 255, 255)
    )
    $hlBrush.WrapMode = [System.Drawing.Drawing2D.WrapMode]::TileFlipXY
    $g.FillPath($hlBrush, $hlPath)

    # Subtle border rim
    [float]$rimW = [math]::Max(1.0, $Size * 0.022)
    $rimPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(100, 255, 255, 255), $rimW)
    $g.DrawPath($rimPen, $bgPath)

    # 4-pane stylized Windows mark
    [float]$gridSize = $Size * 0.44
    [float]$gx = $Size * 0.21
    [float]$gy = $Size * 0.21
    [float]$gap = [math]::Max(1.2, $Size * 0.045)
    [float]$tile = ($gridSize - $gap) / 2.0
    [float]$tileRad = [math]::Max(0.8, $Size * 0.035)
    [float]$gx2 = $gx + $tile + $gap
    [float]$gy2 = $gy + $tile + $gap

    $paneBrushes = @(
        (New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(250, 255, 255, 255))),
        (New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(230, 224, 242, 254))),
        (New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(230, 224, 242, 254))),
        (New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(205, 186, 230, 253)))
    )
    $xs = @($gx, $gx2, $gx, $gx2)
    $ys = @($gy, $gy, $gy2, $gy2)

    for ($i = 0; $i -lt 4; $i++) {
        $tp = New-RoundedRectPath $xs[$i] $ys[$i] $tile $tile $tileRad
        $g.FillPath($paneBrushes[$i], $tp)
        $tp.Dispose()
    }

    # Lower-right Secure Flash Badge
    [float]$bx = $Size * 0.54
    [float]$by = $Size * 0.54
    [float]$bw = $Size * 0.32
    [float]$bh = $Size * 0.32
    [float]$br = $bw * 0.48
    $badgeCircle = New-RoundedRectPath $bx $by $bw $bh $br
    $badgeBg = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(245, 15, 23, 42))
    [float]$bpW = [math]::Max(1.0, $Size * 0.028)
    $badgePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(245, 56, 189, 248), $bpW)
    $g.FillPath($badgeBg, $badgeCircle)
    $g.DrawPath($badgePen, $badgeCircle)

    # Lightning bolt inside badge
    $bolt = [System.Drawing.PointF[]]@(
        (New-Pt ($bx + $bw * 0.56) ($by + $bh * 0.18)),
        (New-Pt ($bx + $bw * 0.28) ($by + $bh * 0.54)),
        (New-Pt ($bx + $bw * 0.50) ($by + $bh * 0.54)),
        (New-Pt ($bx + $bw * 0.42) ($by + $bh * 0.84)),
        (New-Pt ($bx + $bw * 0.74) ($by + $bh * 0.46)),
        (New-Pt ($bx + $bw * 0.52) ($by + $bh * 0.46))
    )
    $boltBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 52, 211, 153))
    $g.FillPolygon($boltBrush, $bolt)

    if ($SavePngPath) {
        $bmp.Save($SavePngPath, [System.Drawing.Imaging.ImageFormat]::Png)
    }

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bytes = $ms.ToArray()

    $ms.Dispose(); $boltBrush.Dispose(); $badgePen.Dispose(); $badgeBg.Dispose(); $badgeCircle.Dispose()
    foreach ($pb in $paneBrushes) { $pb.Dispose() }
    $rimPen.Dispose(); $hlBrush.Dispose(); $hlPath.Dispose(); $bgBrush.Dispose(); $bgPath.Dispose()
    $g.Dispose(); $bmp.Dispose()

    return ,$bytes
}

$sizes = @(16, 32, 48, 256)
$images = @()
foreach ($s in $sizes) {
    $preview = if ($s -eq 256 -and $PreviewPngPath) { $PreviewPngPath } else { "" }
    $images += [pscustomobject]@{ Size = $s; Bytes = (Render-IconPngBytes -Size $s -SavePngPath $preview) }
}

$fs = [System.IO.File]::Create($OutIcoPath)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([uint16]0)
$bw.Write([uint16]1)
$bw.Write([uint16]$images.Count)

$offset = 6 + (16 * $images.Count)
foreach ($img in $images) {
    $wh = if ($img.Size -ge 256) { [byte]0 } else { [byte]$img.Size }
    $bw.Write($wh)
    $bw.Write($wh)
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]32)
    $bw.Write([uint32]$img.Bytes.Length)
    $bw.Write([uint32]$offset)
    $offset += $img.Bytes.Length
}
foreach ($img in $images) {
    $bw.Write([byte[]]$img.Bytes)
}
$bw.Dispose()
$fs.Dispose()
Write-Host "[OK] Generated multi-resolution icon: $OutIcoPath ($((Get-Item $OutIcoPath).Length) bytes)"
