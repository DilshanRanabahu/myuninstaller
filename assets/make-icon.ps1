param([string]$OutDir)
# Draws the MyUninstaller icon: graphite tile, 3x3 grid, top-right tile lifting out in teal.
# Writes icon-1024.png, icon-64.png, app.ico (16..256) and preview.png into $OutDir.
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $OutDir | Out-Null

function C($hex, $a = 255) { $c = [System.Drawing.ColorTranslator]::FromHtml($hex); [System.Drawing.Color]::FromArgb($a, $c) }
$TileC = C '#1C1E22'; $CellC = C '#E9ECF0'; $Teal = C '#2BB3A3'; $SlotC = C '#80868E'

function RoundRect([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
  $p = New-Object System.Drawing.Drawing2D.GraphicsPath
  if ($r -le 0) { $p.AddRectangle((New-Object System.Drawing.RectangleF $x, $y, $w, $h)); return $p }
  $d = 2 * $r
  $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
  $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
  $p.CloseFigure(); $p
}

function Render([int]$s) {
  $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.Clear([System.Drawing.Color]::Transparent)

  if ($s -lt 32) {
    # Small sizes: snapped to whole pixels, no dashed slot, no shadow, no tilt.
    $m = [math]::Max(1, [math]::Round($s / 16.0))
    $cell = [math]::Round($s * 168 / 1024.0); $gap = 1
    $total = 3 * $cell + 2 * $gap; $start = [math]::Floor(($s - $total) / 2.0) + 1
    $g.FillPath((New-Object System.Drawing.SolidBrush $TileC), (RoundRect $m $m ($s - 2 * $m) ($s - 2 * $m) ([math]::Round($s * 0.19))))
    $cb = New-Object System.Drawing.SolidBrush $CellC
    for ($r = 0; $r -lt 3; $r++) { for ($c = 0; $c -lt 3; $c++) {
      if ($r -eq 0 -and $c -eq 2) { continue }
      $g.FillPath($cb, (RoundRect ($start + $c * ($cell + $gap)) ($start + $r * ($cell + $gap)) $cell $cell ([math]::Min(1, $cell / 4))))
    } }
    $tx = $start + 2 * ($cell + $gap) + 1; $ty = $start - 1
    $g.FillPath((New-Object System.Drawing.SolidBrush $Teal), (RoundRect $tx $ty $cell $cell 1))
  } else {
    $k = $s / 1024.0
    $g.ScaleTransform($k, $k)
    $tile = RoundRect 64 64 896 896 192
    $g.FillPath((New-Object System.Drawing.SolidBrush $TileC), $tile)
    # Faint hairline so the tile still has an edge on a dark taskbar
    $g.DrawPath((New-Object System.Drawing.Pen (C '#FFFFFF' 22), ([math]::Max(8, 1.0 / $k))), (RoundRect 68 68 888 888 188))

    $cell = 168; $gap = 40; $start = 220
    $cb = New-Object System.Drawing.SolidBrush $CellC
    for ($r = 0; $r -lt 3; $r++) { for ($c = 0; $c -lt 3; $c++) {
      if ($r -eq 0 -and $c -eq 2) { continue }
      $g.FillPath($cb, (RoundRect ($start + $c * ($cell + $gap)) ($start + $r * ($cell + $gap)) $cell $cell 36))
    } }

    $sx = $start + 2 * ($cell + $gap); $sy = $start
    if ($s -ge 48) {
      $pen = New-Object System.Drawing.Pen $SlotC, 14
      $pen.DashPattern = [single[]](2.4, 1.6); $pen.DashCap = 'Round'; $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
      $g.DrawPath($pen, (RoundRect ($sx + 7) ($sy + 7) ($cell - 14) ($cell - 14) 32))
    } else {
      $g.DrawPath((New-Object System.Drawing.Pen (C '#80868E' 150), (1.2 / $k)), (RoundRect ($sx + 10) ($sy + 10) ($cell - 20) ($cell - 20) 30))
    }

    # Teal tile: lifted up and to the right, tilted 15 degrees clockwise
    $cx = $sx + $cell / 2 + 84; $cy = $sy + $cell / 2 - 84; $t = 184
    $lift = RoundRect (-$t / 2) (-$t / 2) $t $t 40
    $state = $g.Save()
    $g.TranslateTransform($cx, $cy); $g.RotateTransform(15)
    if ($s -ge 48) {
      foreach ($i in 1..4) {
        $g.TranslateTransform(0, 6); $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(34, 0, 0, 0))), $lift)
      }
      $g.TranslateTransform(0, -24)
    }
    $g.FillPath((New-Object System.Drawing.SolidBrush $Teal), $lift)
    $g.Restore($state)
  }
  $g.Dispose(); $bmp
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 96, 128, 256
$pngs = @{}
foreach ($s in $sizes) {
  $b = Render $s; $ms = New-Object System.IO.MemoryStream; $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
  $pngs[$s] = $ms.ToArray(); $b.Dispose()
}
$big = Render 1024; $big.Save("$OutDir\icon-1024.png"); $big.Dispose()
[IO.File]::WriteAllBytes("$OutDir\icon-64.png", $pngs[64])

# ICO with PNG-compressed frames (supported since Windows Vista)
$fs = [IO.File]::Create("$OutDir\app.ico"); $w = New-Object IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
foreach ($s in $sizes) {
  $d = if ($s -ge 256) { 0 } else { $s }
  $w.Write([byte]$d); $w.Write([byte]$d); $w.Write([byte]0); $w.Write([byte]0)
  $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$pngs[$s].Length); $w.Write([uint32]$offset)
  $offset += $pngs[$s].Length
}
foreach ($s in $sizes) { $w.Write($pngs[$s]) }
$w.Close()

# Preview: every size at 1:1 on dark and light, plus 16/24/32 enlarged 6x
$pv = New-Object System.Drawing.Bitmap 900, 420; $g = [System.Drawing.Graphics]::FromImage($pv)
$g.FillRectangle((New-Object System.Drawing.SolidBrush (C '#202020')), 0, 0, 900, 210)
$g.FillRectangle((New-Object System.Drawing.SolidBrush (C '#F3F3F3')), 0, 210, 900, 210)
$x = 10
foreach ($s in 16, 20, 24, 32, 48, 64) {
  $im = [System.Drawing.Image]::FromStream((New-Object IO.MemoryStream (, $pngs[$s])))
  $g.DrawImage($im, $x, 20, $s, $s); $g.DrawImage($im, $x, 230, $s, $s); $x += $s + 16
}
$g.InterpolationMode = 'NearestNeighbor'; $g.PixelOffsetMode = 'Half'; $x = 380
foreach ($s in 16, 24, 32) {
  $im = [System.Drawing.Image]::FromStream((New-Object IO.MemoryStream (, $pngs[$s])))
  $g.DrawImage($im, $x, 20, $s * 6, $s * 6); $g.DrawImage($im, $x, 230, $s * 6, $s * 6); $x += $s * 6 + 12
}
$pv.Save("$OutDir\preview.png"); $g.Dispose(); $pv.Dispose()
Get-ChildItem $OutDir | Select-Object Name, Length


