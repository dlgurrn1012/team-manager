# 축구공 아이콘(soccer.ico) 만들기: 여러 크기 PNG를 그려서 ICO 하나로 묶음
Add-Type -AssemblyName System.Drawing

function Get-Pentagon([double]$cx, [double]$cy, [double]$r, [double]$rotDeg) {
    $pts = @()
    for ($i = 0; $i -lt 5; $i++) {
        $a = ($rotDeg + 72 * $i) * [Math]::PI / 180
        $pts += [System.Drawing.PointF]::new([float]($cx + $r * [Math]::Cos($a)), [float]($cy + $r * [Math]::Sin($a)))
    }
    return ,$pts
}

function New-BallPng([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = [Math]::Max(1, $size * 0.04)
    $d = $size - 2 * $pad
    $c = $size / 2.0
    $R = $d / 2.0
    $ink = [System.Drawing.Color]::FromArgb(255, 28, 31, 29)

    # 공 바탕
    $ballRect = [System.Drawing.RectangleF]::new($pad, $pad, $d, $d)
    $shade = New-Object System.Drawing.Drawing2D.LinearGradientBrush($ballRect, [System.Drawing.Color]::White, [System.Drawing.Color]::FromArgb(255, 214, 219, 214), 60)
    $g.FillEllipse($shade, $ballRect)

    # 공 안쪽만 그리도록 자르기
    $clip = New-Object System.Drawing.Drawing2D.GraphicsPath
    $clip.AddEllipse($ballRect)
    $g.SetClip($clip)

    $black = New-Object System.Drawing.SolidBrush $ink
    $lineW = [Math]::Max(1.0, $size * 0.035)
    $pen = New-Object System.Drawing.Pen $ink, $lineW

    # 가운데 오각형
    $pr = $R * 0.34
    $center = Get-Pentagon $c $c $pr -90
    $g.FillPolygon($black, $center)

    # 바깥 오각형 5개: 가운데 오각형의 변 바깥쪽, 가장자리에 걸쳐 일부만 보임
    for ($i = 0; $i -lt 5; $i++) {
        $deg = -90 + 72 * $i + 36
        $ang = $deg * [Math]::PI / 180
        $ox = $c + $R * 1.0 * [Math]::Cos($ang)
        $oy = $c + $R * 1.0 * [Math]::Sin($ang)
        $g.FillPolygon($black, (Get-Pentagon $ox $oy ($pr * 0.9) ($deg + 180)))
    }
    # 이음선: 가운데 오각형 꼭짓점에서 바깥으로
    for ($i = 0; $i -lt 5; $i++) {
        $ang = (-90 + 72 * $i) * [Math]::PI / 180
        $g.DrawLine($pen, $center[$i], [System.Drawing.PointF]::new([float]($c + $R * 1.05 * [Math]::Cos($ang)), [float]($c + $R * 1.05 * [Math]::Sin($ang))))
    }
    $g.ResetClip()

    # 테두리
    $edge = New-Object System.Drawing.Pen $ink, ([Math]::Max(1.0, $size * 0.03))
    $g.DrawEllipse($edge, $ballRect)
    $g.Dispose()

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return ,$ms.ToArray()
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$images = foreach ($s in $sizes) { ,(New-BallPng $s) }

$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $images[$i].Length
    $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32)
    $w.Write([UInt32]$len); $w.Write([UInt32]$offset)
    $offset += $len
}
foreach ($img in $images) { $w.Write($img) }
$w.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $PSScriptRoot "soccer.ico"), $out.ToArray())
[System.IO.File]::WriteAllBytes((Join-Path $args[0] "soccer-preview.png"), $images[-1])
"soccer.ico 만듦"
