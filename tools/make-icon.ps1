# 生成 CsConvert 应用图标 (多尺寸 ICO)
# 用法: pwsh -File tools\make-icon.ps1 -Out assets\app.ico
param(
    [string]$Out = "$PSScriptRoot\..\assets\app.ico",
    [string]$PreviewDir = ""
)
Add-Type -AssemblyName System.Drawing

function New-Tile([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    return $bmp
}

function New-IconBitmap([int]$s) {
    $bmp = New-Tile $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.TextRenderingHint = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = if ($s -le 24) { 0 } else { [Math]::Max(0, [int]($s * 0.015)) }
    $w = $s - $pad * 2
    $d = if ($s -le 24) { 8 } else { [Math]::Max(6, [int]($w * 0.49)) }
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($pad, $pad, $d, $d, 180, 90)
    $path.AddArc($pad + $w - $d, $pad, $d, $d, 270, 90)
    $path.AddArc($pad + $w - $d, $pad + $w - $d, $d, $d, 0, 90)
    $path.AddArc($pad, $pad + $w - $d, $d, $d, 90, 90)
    $path.CloseFigure()

    $rect = New-Object System.Drawing.Rectangle($pad, $pad, $w, $w)
    $c1 = if ($s -le 24) { [System.Drawing.Color]::FromArgb(255, 20, 40, 92) } else { [System.Drawing.Color]::FromArgb(255, 13, 28, 66) }
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect, $c1, [System.Drawing.Color]::FromArgb(255, 43, 105, 246), 90.0)
    $g.FillPath($bg, $path)

    if ($s -ge 48) {
        $sheenRect = New-Object System.Drawing.Rectangle($pad, $pad, $w, [int]($w * 0.5))
        $sheen = New-Object System.Drawing.Drawing2D.LinearGradientBrush($sheenRect, [System.Drawing.Color]::FromArgb(38, 255, 255, 255), [System.Drawing.Color]::FromArgb(0, 255, 255, 255), 90.0)
        $g.SetClip($path)
        $g.FillRectangle($sheen, $sheenRect)
        $g.ResetClip()
        $sheen.Dispose()
    }

    $sf = New-Object System.Drawing.StringFormat
    $sf.Alignment = 'Center'
    $sf.LineAlignment = 'Center'
    $amber = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 255, 190, 80))

    if ($s -le 24) {
        # 小尺寸: 只放两个字母, 放大字号保证像素清晰
        $f = New-Object System.Drawing.Font('Segoe UI', [float]($s * 0.81), [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
        $rfC = [System.Drawing.RectangleF]::new([float](-1.5), [float]0, [float]($s * 0.57), [float]$s)
        $rfJ = [System.Drawing.RectangleF]::new([float]($s * 0.53), [float]0, [float]($s * 0.57), [float]$s)
        $white = [System.Drawing.Brushes]::White
        $g.DrawString('C', $f, $white, $rfC, $sf)
        $g.DrawString('J', $f, $amber, $rfJ, $sf)
        $f.Dispose()
    }
    else {
        # 大尺寸: C -> J, 中间加箭头
        $f = New-Object System.Drawing.Font('Segoe UI', [float]($s * 0.46), [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
        $top = [float]($s * 0.10)
        $h = [float]($s * 0.80)
        $rfC = [System.Drawing.RectangleF]::new([float]($s * 0.05), $top, [float]($s * 0.38), $h)
        $rfJ = [System.Drawing.RectangleF]::new([float]($s * 0.57), $top, [float]($s * 0.38), $h)
        $white = [System.Drawing.Brushes]::White
        $g.DrawString('C', $f, $white, $rfC, $sf)
        $g.DrawString('J', $f, $amber, $rfJ, $sf)

        $cy = [float]($s * 0.50)
        $x1 = [float]($s * 0.435)
        $x2 = [float]($s * 0.565)
        $th = [float][Math]::Max(1.0, $s * 0.045)
        $headW = [float]($s * 0.075)
        $shaftEnd = [float]($x2 - $headW)
        $shaft = New-Object System.Drawing.Drawing2D.GraphicsPath
        $shaft.AddRectangle((New-Object System.Drawing.RectangleF($x1, ($cy - $th / 2), ($shaftEnd - $x1), $th)))
        $g.FillPath([System.Drawing.Brushes]::White, $shaft)
        $tri = New-Object System.Drawing.Drawing2D.GraphicsPath
        $pts = New-Object 'System.Drawing.PointF[]' 3
        $pts[0] = New-Object System.Drawing.PointF($shaftEnd, ($cy - $s * 0.08))
        $pts[1] = New-Object System.Drawing.PointF($x2, $cy)
        $pts[2] = New-Object System.Drawing.PointF($shaftEnd, ($cy + $s * 0.08))
        $tri.AddPolygon($pts)
        $g.FillPath([System.Drawing.Brushes]::White, $tri)
        $shaft.Dispose()
        $tri.Dispose()
        $f.Dispose()
    }

    $amber.Dispose()
    $bg.Dispose()
    $path.Dispose()
    $g.Dispose()
    return $bmp
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$pngs = @()
foreach ($s in $sizes) {
    $b = New-IconBitmap $s
    $ms = New-Object System.IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs += , @{ Size = $s; Bytes = $ms.ToArray() }
    if ($PreviewDir -and $PreviewDir.Length -gt 0) {
        $b.Save((Join-Path $PreviewDir "final-$s.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    }
    $ms.Dispose()
    $b.Dispose()
}

# 组装 ICO (每帧为 PNG 数据, Vista+ 支持)
$fs = [System.IO.File]::Create($Out)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([UInt16]0)              # reserved
$bw.Write([UInt16]1)              # type = icon
$bw.Write([UInt16]$pngs.Count)    # count
$offset = 6 + 16 * $pngs.Count
foreach ($p in $pngs) {
    $dim = if ($p.Size -ge 256) { 0 } else { $p.Size }
    $bw.Write([Byte]$dim)
    $bw.Write([Byte]$dim)
    $bw.Write([Byte]0)            # color count
    $bw.Write([Byte]0)            # reserved
    $bw.Write([UInt16]1)          # planes
    $bw.Write([UInt16]32)         # bit count
    $bw.Write([UInt32]$p.Bytes.Length)
    $bw.Write([UInt32]$offset)
    $offset += $p.Bytes.Length
}
foreach ($p in $pngs) { $bw.Write($p.Bytes) }
$bw.Flush()
$bw.Dispose()
$fs.Dispose()

Write-Output ("ICO written: {0} ({1} bytes, {2} sizes)" -f $Out, (Get-Item $Out).Length, $pngs.Count)