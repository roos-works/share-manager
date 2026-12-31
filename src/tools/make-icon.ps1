# Draws app.ico: two servers with a connection between them, in the Roos Works colours.
# Every size is drawn by itself on whole pixels, so the small ones stay sharp.
#   powershell -ExecutionPolicy Bypass -File make-icon.ps1 [-Out file.ico] [-Sheet preview.png]
param([string]$Out = (Join-Path $PSScriptRoot '..\app.ico'), [string]$Sheet)
Add-Type -AssemblyName System.Drawing
$pink, $white, $green, $dark = '#FF4D6D', '#F4F7FB', '#3DDC97', '#0E1726' | ForEach-Object { [Drawing.ColorTranslator]::FromHtml($_) }

# The small sizes, in pixels: line, left edge, top and bottom of the upper server, light.
$small = @{ 16 = 1, 2, 1, 6, 2; 20 = 1, 2, 1, 8, 2; 24 = 2, 2, 1, 10, 2; 32 = 2, 4, 3, 14, 4 }

function New-Picture([int]$px) {
    $s = $px / 64                                                    # the drawing is made on a field of 64 by 64
    $pen = if ($px -le 16) { 1.25 } elseif ($px -lt 64) { [math]::Max(1, [math]::Round(4 * $s)) } else { 3.2 * $s }
    $half = if ($px -ge 64) { $null } elseif ([math]::Round($pen) % 2) { .5 } else { 0 }
    # Moves a line to whole pixels.
    function At([double]$v) { if ($null -eq $half) { $v * $s } else { [math]::Floor($v * $s + (.5 - $half)) + $half } }
    $b = New-Object Drawing.Bitmap $px, $px, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'Half'
    $r = 14.5 * $s * 2; $tile = New-Object Drawing.Drawing2D.GraphicsPath
    $tile.AddArc(0, 0, $r, $r, 180, 90); $tile.AddArc($px - $r, 0, $r, $r, 270, 90); $tile.AddArc($px - $r, $px - $r, $r, $r, 0, 90); $tile.AddArc(0, $px - $r, $r, $r, 90, 90); $tile.CloseFigure()
    $g.FillPath((New-Object Drawing.SolidBrush $dark), $tile)
    if ($small[$px]) {
        $line, $x, $top, $end, $dot = $small[$px]; $wide = $px - 2 * $x; $high = $end - $top + 1
        function Fill($c, $fx, $fy, $fw, $fh) { $g.FillRectangle((New-Object Drawing.SolidBrush $c), [int]$fx, [int]$fy, [int]$fw, [int]$fh) }
        $g.SmoothingMode = 'None'
        Fill $white ($px / 2 - 1) ($end + 1) 2 ($px - 2 * ($end + 1))
        foreach ($y in $top, ($px - 1 - $end)) {
            Fill $pink $x $y $wide $high
            Fill $dark ($x + $line) ($y + $line) ($wide - 2 * $line) ($high - 2 * $line)
            for ($i = 0; $i -lt $line; $i++) { foreach ($cy in ($y + $i), ($y + $high - 1 - $i)) { $n = $line - $i; Fill $dark $x $cy $n 1; Fill $dark ($x + $wide - $n) $cy $n 1 } }
            $in = $line + [math]::Max(1, $px / 16)
            Fill $green ($x + $in) ($y + ($high - $dot) / 2) $dot $dot
            if ($dot -eq 4) { foreach ($cx in 0, 3) { foreach ($cy in 0, 3) { Fill $dark ($x + $in + $cx) ($y + ($high - 4) / 2 + $cy) 1 1 } } }
            Fill $white ($px / 2) ($y + $high / 2 - 1) ($x + $wide - $in - $px / 2) 2
        }
        $g.Dispose(); return $b
    }
    function Pen($c) { $p = New-Object Drawing.Pen $c, $pen; $p.LineJoin = 'Round'; $p.StartCap = $p.EndCap = 'Round'; $p }
    $left, $right, $cut = (At 11), ($px - (At 11)), (4 * $s)
    if ($px -le 24) { $cut = 1.2 }
    $rows = @(@((At 12), (At 27)), @(($px - (At 27)), ($px - (At 12))))
    $middle = if ($px -lt 64) { [math]::Floor($px / 2) + $half } else { $px / 2 }
    $g.DrawLine((Pen $white), [single]$middle, [single]($rows[0][1] + $pen), [single]$middle, [single]($rows[1][0] - $pen))
    foreach ($row in $rows) {
        $t, $d = $row; $y = ($t + $d) / 2
        $g.DrawPolygon((Pen $pink), [Drawing.PointF[]]@(@(($left + $cut), $t), @(($right - $cut), $t), @($right, ($t + $cut)), @($right, ($d - $cut)), @(($right - $cut), $d), @(($left + $cut), $d), @($left, ($d - $cut)), @($left, ($t + $cut)) | ForEach-Object { New-Object Drawing.PointF $_[0], $_[1] }))
        $dot = [math]::Max(2, 5.6 * $s); $x = $left + 9 * $s
        $g.FillEllipse((New-Object Drawing.SolidBrush $green), [single]($x - $dot / 2), [single]($y - $dot / 2), [single]$dot, [single]$dot)
        $g.DrawLine((Pen $white), [single]($px * .5), [single]$y, [single]($right - 9 * $s), [single]$y)
    }
    $g.Dispose(); $b
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pictures = $sizes | ForEach-Object { New-Picture $_ }
$data = foreach ($b in $pictures) {
    $m = New-Object IO.MemoryStream
    if ($b.Width -ge 128) { $b.Save($m, [Drawing.Imaging.ImageFormat]::Png) }
    else {
        $w = New-Object IO.BinaryWriter $m; $n = $b.Width
        $w.Write([int]40); $w.Write([int]$n); $w.Write([int]($n * 2)); $w.Write([int16]1); $w.Write([int16]32); 1..6 | ForEach-Object { $w.Write([int]0) }
        for ($y = $n - 1; $y -ge 0; $y--) { for ($x = 0; $x -lt $n; $x++) { $w.Write([int]$b.GetPixel($x, $y).ToArgb()) } }
        $w.Write((New-Object byte[] ([math]::Ceiling($n / 32) * 4 * $n)))
    }
    , $m.ToArray()
}
$f = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $f
$w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$sizes.Count); $at = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) { $n = [byte]($sizes[$i] % 256); $w.Write($n); $w.Write($n); $w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]32); $w.Write([int]$data[$i].Length); $w.Write([int]$at); $at += $data[$i].Length }
$data | ForEach-Object { $w.Write([byte[]]$_) }
[IO.File]::WriteAllBytes($Out, $f.ToArray())

if ($Sheet) {   # each size as it is, and the small ones enlarged
    $o = New-Object Drawing.Bitmap 1000, 560; $g = [Drawing.Graphics]::FromImage($o); $g.Clear([Drawing.Color]::FromArgb(150, 160, 175)); $g.InterpolationMode = 'NearestNeighbor'; $g.PixelOffsetMode = 'Half'
    $x = 10; foreach ($b in $pictures) { $g.DrawImage($b, $x, 10, $b.Width, $b.Height); $x += $b.Width + 12 }
    $x = 10; foreach ($b in $pictures[0..3]) { $k = [math]::Floor(230 / $b.Width); $g.DrawImage($b, $x, 300, $b.Width * $k, $b.Height * $k); $x += 240 }
    $o.Save($Sheet)
}
