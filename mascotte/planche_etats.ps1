# Planche de controle des etats : 6 images par etat (128 px) + icones 32 et 20 px (fond clair et sombre).
$dir = Join-Path $PSScriptRoot 'out\etats'
Add-Type -AssemblyName System.Drawing
$states = 'ok', 'effort', 'charge', 'chaud', 'alerte', 'dodo'
$cell = 112; $W = 6 * $cell + 260; $H = $states.Count * $cell
$sheet = New-Object Drawing.Bitmap $W, $H; $g = [Drawing.Graphics]::FromImage($sheet)
$g.Clear([Drawing.Color]::FromArgb(228, 228, 228)); $g.InterpolationMode = 'HighQualityBicubic'
$font = New-Object Drawing.Font 'Segoe UI', 9
for ($r = 0; $r -lt $states.Count; $r++) {
  $s = $states[$r]; $y = $r * $cell
  for ($f = 0; $f -lt 6; $f++) {
    $im = [Drawing.Image]::FromFile("$dir\${s}_$f.png"); $g.DrawImage($im, $f * $cell, $y, $cell, $cell); $im.Dispose() }
  $g.DrawString($s, $font, [Drawing.Brushes]::Black, 2, $y + 2)
  $im = [Drawing.Image]::FromFile("$dir\${s}_0.png"); $x = 6 * $cell + 10
  foreach ($bg in @([Drawing.Color]::FromArgb(243, 243, 243), [Drawing.Color]::FromArgb(32, 32, 32))) {
    foreach ($z in 32, 20) {
      $b = New-Object Drawing.Bitmap $z, $z; $gb = [Drawing.Graphics]::FromImage($b); $gb.Clear($bg)
      $gb.InterpolationMode = 'HighQualityBicubic'; $gb.PixelOffsetMode = 'HighQuality'; $gb.DrawImage($im, 0, 0, $z, $z); $gb.Dispose()
      $g.InterpolationMode = 'NearestNeighbor'; $g.PixelOffsetMode = 'Half'
      $g.DrawImage($b, $x, $y + 20, $z * 2, $z * 2); $g.DrawImage($b, $x + $z * 2 + 2, $y + 20 + $z, $z, $z)
      $x += $z * 3 + 8; $b.Dispose() } }
  $im.Dispose(); $g.InterpolationMode = 'HighQualityBicubic'
}
$sheet.Save((Join-Path $PSScriptRoot 'out\planche_etats.png')); $g.Dispose(); $sheet.Dispose(); "ok"
