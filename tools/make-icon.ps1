# 画 mod 的图标（mod\icon.png，512×512）：淡粉到淡紫的底，一个带猫耳的对话气泡。
# VPet 的 MOD 管理和创意工坊都用它。想换图标：改这里的形状和颜色，跑一遍：
#   .\tools\make-icon.ps1 -Out .\mod\icon.png
param([string]$Out)
Add-Type -AssemblyName System.Drawing
$S = 512
$bmp = New-Object System.Drawing.Bitmap $S, $S
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality

function C([int]$a, [int]$r, [int]$gg, [int]$b) { [System.Drawing.Color]::FromArgb($a, $r, $gg, $b) }

# background: pale pink -> pale lavender
$bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.Point 0, 0), (New-Object System.Drawing.Point $S, $S), (C 255 253 235 241), (C 255 234 229 248)
$g.FillRectangle($bg, 0, 0, $S, $S)

function RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}
function Poly($pts) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $arr = @(); foreach ($q in $pts) { $arr += New-Object System.Drawing.PointF $q[0], $q[1] }
    $p.AddPolygon([System.Drawing.PointF[]]$arr)
    return $p
}

# bubble = rounded body + two cat ears + a tail
$body = RoundRect 92 158 328 236 96
$earL = Poly @(@(128, 222), @(146, 96), @(236, 168))
$earR = Poly @(@(384, 222), @(366, 96), @(276, 168))
$tail = Poly @(@(152, 360), @(122, 432), @(230, 384))

# soft shadow (offset copy)
$shadow = New-Object System.Drawing.SolidBrush (C 70 186 150 190)
$m = New-Object System.Drawing.Drawing2D.Matrix
$m.Translate(0, 12)
foreach ($p in @($body, $earL, $earR, $tail)) { $c = $p.Clone(); $c.Transform($m); $g.FillPath($shadow, $c) }

$white = New-Object System.Drawing.SolidBrush (C 255 255 255 255)
$joinPen = New-Object System.Drawing.Pen (C 255 255 255 255), 18
$joinPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
foreach ($p in @($earL, $earR, $tail)) { $g.FillPath($white, $p); $g.DrawPath($joinPen, $p) }
$g.FillPath($white, $body)

# inner ears
$pinkIn = New-Object System.Drawing.SolidBrush (C 255 248 205 218)
$g.FillPath($pinkIn, (Poly @(@(152, 196), @(160, 128), @(212, 170))))
$g.FillPath($pinkIn, (Poly @(@(360, 196), @(352, 128), @(300, 170))))

# face: happy closed eyes, small w mouth, blush
$ink = New-Object System.Drawing.Pen (C 255 112 92 118), 10
$ink.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
$ink.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
$g.DrawArc($ink, 178, 250, 56, 40, 200, 140)
$g.DrawArc($ink, 278, 250, 56, 40, 200, 140)
$mouth = New-Object System.Drawing.Pen (C 255 112 92 118), 8
$mouth.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
$mouth.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
$g.DrawArc($mouth, 228, 292, 28, 24, 0, 180)
$g.DrawArc($mouth, 256, 292, 28, 24, 0, 180)
$blush = New-Object System.Drawing.SolidBrush (C 150 246 170 192)
$g.FillEllipse($blush, 150, 300, 48, 26)
$g.FillEllipse($blush, 314, 300, 48, 26)

# little heart top-right
$h = New-Object System.Drawing.Drawing2D.GraphicsPath
$hx = 398; $hy = 92; $hs = 64
$h.AddBezier($hx + $hs / 2, $hy + $hs * 0.28, $hx + $hs / 2, $hy - $hs * 0.05, $hx - $hs * 0.05, $hy - $hs * 0.05, $hx, $hy + $hs * 0.3)
$h.AddBezier($hx, $hy + $hs * 0.3, $hx + $hs * 0.02, $hy + $hs * 0.6, $hx + $hs * 0.3, $hy + $hs * 0.75, $hx + $hs / 2, $hy + $hs * 0.95)
$h.AddBezier($hx + $hs / 2, $hy + $hs * 0.95, $hx + $hs * 0.7, $hy + $hs * 0.75, $hx + $hs * 0.98, $hy + $hs * 0.6, $hx + $hs, $hy + $hs * 0.3)
$h.AddBezier($hx + $hs, $hy + $hs * 0.3, $hx + $hs * 1.05, $hy - $hs * 0.05, $hx + $hs / 2, $hy - $hs * 0.05, $hx + $hs / 2, $hy + $hs * 0.28)
$h.CloseFigure()
$g.FillPath((New-Object System.Drawing.SolidBrush (C 255 244 143 177)), $h)

$g.Dispose()
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Write-Output ("saved " + (Get-Item $Out).Length + " bytes")

