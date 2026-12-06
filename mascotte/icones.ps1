# Planche de controle : portrait Memoji de reference | rendu face | trois-quarts, puis icones 32 et 20 px
# (tete recadree d'apres la transparence) sur fond clair et sombre de la barre des taches.
param([string]$Tete = "fin_tete", [double]$Haut = 0.86)
$dir = $PSScriptRoot; $out = Join-Path $dir 'out'
Add-Type -AssemblyName System.Drawing
$head = [Drawing.Bitmap]::FromFile("$out\$Tete.png")
# boite englobante des pixels opaques (on garde le haut de l'image : la tete, pas le chandail)
$minX = $head.Width; $maxX = 0; $minY = $head.Height
for ($y = 0; $y -lt $head.Height; $y += 2) { for ($x = 0; $x -lt $head.Width; $x += 2) {
  if ($head.GetPixel($x, $y).A -gt 40 -and ($minY -eq $head.Height -or $y -lt $minY + 230)) { if ($x -lt $minX) { $minX = $x }; if ($x -gt $maxX) { $maxX = $x }; if ($y -lt $minY) { $minY = $y } } } }
$side = [int](($maxX - $minX) * 1.32); $cx = ($minX + $maxX) / 2
$crop = New-Object Drawing.Rectangle ([int]($cx - $side / 2)), ([int]($minY - $side * 0.02)), $side, $side
"recadrage : $crop"
$W = 1280; $H = 480
$sheet = New-Object Drawing.Bitmap $W, $H; $g = [Drawing.Graphics]::FromImage($sheet)
$g.Clear([Drawing.Color]::FromArgb(240, 240, 240)); $g.InterpolationMode = 'HighQualityBicubic'
$x = 10
foreach ($f in "$dir\memoji_reference.png", "$out\fin_face.png", "$out\fin_34.png") {
  $im = [Drawing.Image]::FromFile($f); $g.DrawImage($im, $x, 10, 300, 300); $im.Dispose(); $x += 310 }
$y0 = 325; $xi = 10
foreach ($bg in @([Drawing.Color]::FromArgb(243, 243, 243), [Drawing.Color]::FromArgb(32, 32, 32))) {
  foreach ($s in 32, 20) {
    $b = New-Object Drawing.Bitmap $s, $s; $gb = [Drawing.Graphics]::FromImage($b); $gb.Clear([Drawing.Color]::Transparent)
    $gb.InterpolationMode = 'HighQualityBicubic'; $gb.PixelOffsetMode = 'HighQuality'
    $gb.DrawImage($head, (New-Object Drawing.Rectangle 0, 0, $s, $s), $crop, [Drawing.GraphicsUnit]::Pixel); $gb.Dispose()
    if ($bg.R -gt 100) { $b.Save("$out\icone_$s.png") }
    $tile = New-Object Drawing.Bitmap $s, $s; $gt = [Drawing.Graphics]::FromImage($tile); $gt.Clear($bg); $gt.DrawImage($b, 0, 0); $gt.Dispose()
    $g.InterpolationMode = 'NearestNeighbor'; $g.PixelOffsetMode = 'Half'
    $z = [int](140 * $s / 32); $g.DrawImage($tile, $xi, $y0, $z, $z)
    # taille reelle a cote
    $g.DrawImage($tile, $xi + $z + 6, $y0 + $z - $s, $s, $s)
    $xi += $z + $s + 24; $b.Dispose(); $tile.Dispose()
  }
}
$sheet.Save("$out\planche_finale.png"); $g.Dispose(); $sheet.Dispose(); $head.Dispose()
"planche ok"
