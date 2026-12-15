# Generator ikon aplikasi kustom WinFTP (multi-size .ico + .png)
# Tema GitHub Dark dengan motif panah transfer dua arah bergaya Hugeicons
Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent $PSScriptRoot
$assetsDir = Join-Path $root "src\WinFTP.App\Assets"
if (-not (Test-Path $assetsDir)) {
    New-Item -ItemType Directory -Path $assetsDir -Force | Out-Null
}

function New-RoundedRectPath {
    param(
        [float]$X,
        [float]$Y,
        [float]$Width,
        [float]$Height,
        [float]$Radius
    )
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $Radius * 2.0
    $path.AddArc($X, $Y, $d, $d, 180, 90)
    $path.AddArc($X + $Width - $d, $Y, $d, $d, 270, 90)
    $path.AddArc($X + $Width - $d, $Y + $Height - $d, $d, $d, 0, 90)
    $path.AddArc($X, $Y + $Height - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function Render-WinFtpBitmap {
    param([int]$Size)

    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $g.Clear([System.Drawing.Color]::Transparent)

        $s = [float]$Size / 256.0

        # Kotak dasar rounded GitHub Dark (#0d1117 -> #161b22) dengan border #30363d
        $pad = 12.0 * $s
        $box = 256.0 * $s - ($pad * 2.0)
        $rad = 48.0 * $s
        $rectPath = New-RoundedRectPath -X $pad -Y $pad -Width $box -Height $box -Radius $rad

        $gradRect = New-Object System.Drawing.RectangleF($pad, $pad, $box, $box)
        $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
            $gradRect,
            [System.Drawing.ColorTranslator]::FromHtml("#161b22"),
            [System.Drawing.ColorTranslator]::FromHtml("#0d1117"),
            [System.Drawing.Drawing2D.LinearGradientMode]::Vertical
        )
        $g.FillPath($bgBrush, $rectPath)

        $borderWidth = [Math]::Max(1.2, 6.0 * $s)
        $borderPen = New-Object System.Drawing.Pen([System.Drawing.ColorTranslator]::FromHtml("#30363d"), $borderWidth)
        $g.DrawPath($borderPen, $rectPath)

        $stroke = [Math]::Max(1.6, 15.0 * $s)

        # Panah kanan atas (Upload - biru GitHub #58a6ff)
        $bluePen = New-Object System.Drawing.Pen([System.Drawing.ColorTranslator]::FromHtml("#58a6ff"), $stroke)
        $bluePen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
        $bluePen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
        $bluePen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round

        $g.DrawLine($bluePen, 58 * $s, 96 * $s, 196 * $s, 96 * $s)
        $g.DrawLine($bluePen, 160 * $s, 62 * $s, 196 * $s, 96 * $s)
        $g.DrawLine($bluePen, 160 * $s, 130 * $s, 196 * $s, 96 * $s)

        # Panah kiri bawah (Download - hijau GitHub #3fb950)
        $greenPen = New-Object System.Drawing.Pen([System.Drawing.ColorTranslator]::FromHtml("#3fb950"), $stroke)
        $greenPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
        $greenPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
        $greenPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round

        $g.DrawLine($greenPen, 198 * $s, 162 * $s, 60 * $s, 162 * $s)
        $g.DrawLine($greenPen, 96 * $s, 128 * $s, 60 * $s, 162 * $s)
        $g.DrawLine($greenPen, 96 * $s, 196 * $s, 60 * $s, 162 * $s)

        # Titik aksen status kecil di sudut kanan atas (#2f81f7)
        if ($Size -ge 32) {
            $dotBrush = New-Object System.Drawing.SolidBrush([System.Drawing.ColorTranslator]::FromHtml("#2f81f7"))
            $dotSize = 18.0 * $s
            $g.FillEllipse($dotBrush, 200 * $s, 40 * $s, $dotSize, $dotSize)
            $dotBrush.Dispose()
        }

        $bgBrush.Dispose()
        $borderPen.Dispose()
        $bluePen.Dispose()
        $greenPen.Dispose()
        $rectPath.Dispose()
    }
    finally {
        $g.Dispose()
    }
    return $bmp
}

# Simpan PNG resolusi tinggi (256x256)
$pngPath = Join-Path $assetsDir "logo.png"
$png256 = Render-WinFtpBitmap -Size 256
$png256.Save($pngPath, [System.Drawing.Imaging.ImageFormat]::Png)
$png256.Dispose()

# Bangun file .ico multi-ukuran (PNG-encoded frames standar Windows Vista+)
$sizes = @(16, 24, 32, 48, 64, 128, 256)
$frames = New-Object System.Collections.ArrayList

foreach ($sz in $sizes) {
    $b = Render-WinFtpBitmap -Size $sz
    $ms = New-Object System.IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $b.Dispose()
    [void]$frames.Add(@{ Size = $sz; Bytes = $ms.ToArray() })
    $ms.Dispose()
}

$icoPath = Join-Path $assetsDir "favicon.ico"
$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fs)
try {
    # ICONDIR header
    $bw.Write([UInt16]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]$frames.Count)

    $offset = 6 + (16 * $frames.Count)
    foreach ($f in $frames) {
        $dim = if ($f.Size -ge 256) { [byte]0 } else { [byte]$f.Size }
        $bw.Write($dim)                 # Width
        $bw.Write($dim)                 # Height
        $bw.Write([byte]0)              # ColorCount
        $bw.Write([byte]0)              # Reserved
        $bw.Write([UInt16]1)            # Planes
        $bw.Write([UInt16]32)           # BitCount
        $bw.Write([UInt32]$f.Bytes.Length)
        $bw.Write([UInt32]$offset)
        $offset += $f.Bytes.Length
    }

    foreach ($f in $frames) {
        $bw.Write($f.Bytes)
    }
}
finally {
    $bw.Dispose()
    $fs.Dispose()
}

Write-Host "Generated custom WinFTP app icons:"
Write-Host "  PNG: $pngPath"
Write-Host "  ICO: $icoPath (sizes: $($sizes -join ', '))"
