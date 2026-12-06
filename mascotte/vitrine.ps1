# Images de vitrine pour le README et le profil GitHub, a partir des images des etats (images\<etat>_<n>.png).
# Usage : powershell -ExecutionPolicy Bypass -File mascotte\vitrine.ps1 [-Captures <dossier des bulles capturees>]
# Sortie dans docs\ :
#   demo.png       (APNG anime) les 6 etats cote a cote sur une carte blanche ;
#   mascotte.png   (APNG anime) la mascotte seule, fond transparent ;
#   avatar.png     photo de profil carree ;
#   bulles.png     trois bulles d'explication (si -Captures est donne : sortie de TempGauge.exe --capture).
param([string]$Captures)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @'
using System; using System.IO; using System.Collections.Generic;
public static class Apng {
    static uint[] T = MakeTable();
    static uint[] MakeTable() { var t = new uint[256]; for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; t[n] = c; } return t; }
    static uint Crc(byte[] b) { uint c = 0xFFFFFFFFu; foreach (byte x in b) c = T[(c ^ x) & 0xFF] ^ (c >> 8); return c ^ 0xFFFFFFFFu; }
    static void BE(Stream s, uint v) { s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }
    static void Chunk(Stream s, string type, byte[] data) {
        BE(s, (uint)data.Length); var all = new byte[4 + data.Length];
        for (int i = 0; i < 4; i++) all[i] = (byte)type[i]; Buffer.BlockCopy(data, 0, all, 4, data.Length);
        s.Write(all, 0, all.Length); BE(s, Crc(all));
    }
    static byte[] Bytes(params uint[] v) { var m = new MemoryStream(); foreach (var x in v) BE(m, x); return m.ToArray(); }
    // Lit un PNG : renvoie IHDR et la concatenation des IDAT.
    static void Read(byte[] png, out byte[] ihdr, out byte[] idat) {
        ihdr = null; var d = new MemoryStream(); int p = 8;
        while (p < png.Length) {
            int len = (png[p] << 24) | (png[p+1] << 16) | (png[p+2] << 8) | png[p+3];
            string type = System.Text.Encoding.ASCII.GetString(png, p + 4, 4);
            if (type == "IHDR") { ihdr = new byte[len]; Buffer.BlockCopy(png, p + 8, ihdr, 0, len); }
            if (type == "IDAT") d.Write(png, p + 8, len);
            p += 12 + len;
        }
        idat = d.ToArray();
    }
    public static void Write(string outPath, string[] frames, int delayMs) {
        using (var s = File.Create(outPath)) {
            s.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
            byte[] ihdr, idat; Read(File.ReadAllBytes(frames[0]), out ihdr, out idat);
            uint w = (uint)((ihdr[0] << 24) | (ihdr[1] << 16) | (ihdr[2] << 8) | ihdr[3]);
            uint h = (uint)((ihdr[4] << 24) | (ihdr[5] << 16) | (ihdr[6] << 8) | ihdr[7]);
            Chunk(s, "IHDR", ihdr);
            Chunk(s, "acTL", Bytes((uint)frames.Length, 0));
            uint seq = 0;
            for (int i = 0; i < frames.Length; i++) {
                if (i > 0) Read(File.ReadAllBytes(frames[i]), out ihdr, out idat);
                var fc = new MemoryStream(); BE(fc, seq++); BE(fc, w); BE(fc, h); BE(fc, 0); BE(fc, 0);
                fc.WriteByte((byte)(delayMs >> 8)); fc.WriteByte((byte)delayMs); fc.WriteByte(3); fc.WriteByte(232);
                fc.WriteByte(1); fc.WriteByte(0);   // dispose : effacer ; blend : remplacer
                Chunk(s, "fcTL", fc.ToArray());
                if (i == 0) Chunk(s, "IDAT", idat);
                else { var fd = new byte[4 + idat.Length]; var sq = Bytes(seq++); Buffer.BlockCopy(sq, 0, fd, 0, 4); Buffer.BlockCopy(idat, 0, fd, 4, idat.Length); Chunk(s, "fdAT", fd); }
            }
            Chunk(s, "IEND", new byte[0]);
        }
    }
}
'@

$root = Split-Path $PSScriptRoot
$img  = Join-Path $root 'images'
$docs = Join-Path $root 'docs'
$tmp  = Join-Path $env:TEMP 'tempgauge-vitrine'
New-Item -ItemType Directory -Force $docs, $tmp | Out-Null
$NF = 24
$etats = @(
    @{ n = 'ok';     t = 'Tout va bien' },
    @{ n = 'effort'; t = 'Je travaille fort' },
    @{ n = 'charge'; t = "Trop d'onglets" },
    @{ n = 'chaud';  t = "J'ai chaud !" },
    @{ n = 'alerte'; t = 'SSD en danger' },
    @{ n = 'dodo';   t = 'Dodo' })

function New-G($bmp) {
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
    $g.TextRenderingHint = 'AntiAliasGridFit'; $g
}
function RoundRect($x, $y, $w, $h, $r) {
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $p.AddArc($x, $y, 2*$r, 2*$r, 180, 90); $p.AddArc($x+$w-2*$r, $y, 2*$r, 2*$r, 270, 90)
    $p.AddArc($x+$w-2*$r, $y+$h-2*$r, 2*$r, 2*$r, 0, 90); $p.AddArc($x, $y+$h-2*$r, 2*$r, 2*$r, 90, 90)
    $p.CloseFigure(); $p
}

# 1. demo.png : carte blanche, 6 etats animes avec leur nom
$cell = 150; $pad = 14; $W = $pad*2 + $cell*6; $H = 205
$font = New-Object Drawing.Font 'Segoe UI Semibold', 11
$ink = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(40, 44, 52))
$fmt = New-Object Drawing.StringFormat; $fmt.Alignment = 'Center'
$files = @()
for ($f = 0; $f -lt $NF; $f++) {
    $b = New-Object Drawing.Bitmap $W, $H; $g = New-G $b; $g.Clear([Drawing.Color]::Transparent)
    $card = RoundRect 1 1 ($W-3) ($H-3) 22
    $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::White)), $card)
    $g.DrawPath((New-Object Drawing.Pen ([Drawing.Color]::FromArgb(222, 226, 232)), 1.5), $card)
    for ($i = 0; $i -lt 6; $i++) {
        $src = [Drawing.Image]::FromFile((Join-Path $img "$($etats[$i].n)_$f.png"))
        $g.DrawImage($src, $pad + $i*$cell, 10, $cell, $cell); $src.Dispose()
        $g.DrawString($etats[$i].t, $font, $ink, (New-Object Drawing.RectangleF ($pad + $i*$cell), 165, $cell, 30), $fmt)
    }
    $p = Join-Path $tmp ("demo_{0:D2}.png" -f $f); $b.Save($p, [Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $b.Dispose(); $files += $p
}
[Apng]::Write((Join-Path $docs 'demo.png'), $files, 80)

# 2. mascotte.png : la mascotte seule, fond transparent
$files = @()
for ($f = 0; $f -lt $NF; $f++) {
    $b = New-Object Drawing.Bitmap 220, 220; $g = New-G $b; $g.Clear([Drawing.Color]::Transparent)
    $src = [Drawing.Image]::FromFile((Join-Path $img "ok_$f.png")); $g.DrawImage($src, 0, 0, 220, 220); $src.Dispose()
    $p = Join-Path $tmp ("mascotte_{0:D2}.png" -f $f); $b.Save($p, [Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $b.Dispose(); $files += $p
}
[Apng]::Write((Join-Path $docs 'mascotte.png'), $files, 100)

# 3. avatar.png : photo de profil (GitHub la coupe en cercle)
$b = New-Object Drawing.Bitmap 500, 500; $g = New-G $b
$bg = New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.Point 0, 0), (New-Object Drawing.Point 500, 500), ([Drawing.Color]::FromArgb(120, 190, 255)), ([Drawing.Color]::FromArgb(70, 120, 235))
$g.FillRectangle($bg, 0, 0, 500, 500)
$src = [Drawing.Image]::FromFile((Join-Path $img 'ok_0.png')); $g.DrawImage($src, 10, 30, 480, 480); $src.Dispose()
$b.Save((Join-Path $docs 'avatar.png'), [Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $b.Dispose()

# 4. bulles.png : trois bulles cote a cote
if ($Captures) {
    $noms = 'charge', 'chaud', 'alerte'
    $bm = $noms | ForEach-Object { [Drawing.Image]::FromFile((Join-Path $Captures "bulle_$_.png")) }
    $gap = 24; $W = $gap * ($bm.Count - 1); $H = 0
    foreach ($i in $bm) { $W += $i.Width; if ($i.Height -gt $H) { $H = $i.Height } }
    $b = New-Object Drawing.Bitmap $W, $H; $g = New-G $b; $g.Clear([Drawing.Color]::Transparent)
    $x = 0; foreach ($i in $bm) { $g.DrawImage($i, $x, 0, $i.Width, $i.Height); $x += $i.Width + $gap; $i.Dispose() }
    $b.Save((Join-Path $docs 'bulles.png'), [Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $b.Dispose()
}
Remove-Item $tmp -Recurse -Force
Get-ChildItem $docs | Format-Table Name, @{n='Ko';e={[math]::Round($_.Length/1KB)}} -AutoSize
