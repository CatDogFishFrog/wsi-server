#requires -Version 7.0
<#
.SYNOPSIS
  Image corpus for the stage-6 spike (IMG-2, task 6.1). One-off dev tool, NOT part of the product.
.DESCRIPTION
  Needs ImageMagick (`magick`, v7; on Linux/macOS `convert` v6 is accepted) with png/jpeg/webp/gif/bmp.
  Output is deterministic for a given ImageMagick build (fixed -seed); every generated file is verified
  after writing and the script stops on the first mismatch. The corpus is large: never commit it.
.PARAMETER OutDir
  Output folder. Default: tools/images/corpus (git-ignored).
.PARAMETER HeicDir
  Folder with the owner-provided *.heic files. Default: tests/Wsi.Tests/assets/images.
.PARAMETER BombSide
  Side of the square "decompression bomb" PNG in pixels. Default: 30000.
.EXAMPLE
  pwsh tools/images/make-corpus.ps1
#>
[CmdletBinding()]
param(
    [string]$OutDir,
    [string]$HeicDir,
    [int]$BombSide = 30000
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$scriptDir = $PSScriptRoot
$repoRoot  = (Resolve-Path (Join-Path $scriptDir '../..')).Path
if (-not $OutDir)  { $OutDir  = Join-Path $scriptDir 'corpus' }
if (-not $HeicDir) { $HeicDir = Join-Path $repoRoot 'tests/Wsi.Tests/assets/images' }

# --- tools -------------------------------------------------------------------------------------
if (Get-Command magick -ErrorAction SilentlyContinue) {
    $imExe = 'magick'; $imPre = @(); $idExe = 'magick'; $idPre = @('identify')
}
elseif (-not $IsWindows -and (Get-Command convert -ErrorAction SilentlyContinue) -and ((& convert -version) -join ' ') -match 'ImageMagick') {
    $imExe = 'convert'; $imPre = @(); $idExe = 'identify'; $idPre = @()   # ImageMagick 6
}
else { throw "ImageMagick not found (need 'magick' v7; install: winget install ImageMagick.ImageMagick)" }

$heicSrc = @(Get-ChildItem -LiteralPath $HeicDir -Filter *.heic -File -ErrorAction SilentlyContinue | Sort-Object Name)
if ($heicSrc.Count -eq 0) { throw "no *.heic in '$HeicDir' (task 6.0: owner files are required)" }

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path
$work = '.work'

# --- helpers -----------------------------------------------------------------------------------
function IM {            # run ImageMagick; relative paths only (cwd is the corpus folder)
    & $imExe @imPre @args
    if ($LASTEXITCODE -ne 0) { throw "ImageMagick failed (exit $LASTEXITCODE): $imExe $($args -join ' ')" }
}
function ID {            # run identify, return its stdout as a single string
    $o = & $idExe @idPre @args
    if ($LASTEXITCODE -ne 0) { throw "identify failed (exit $LASTEXITCODE): $($args -join ' ')" }
    ($o -join '')
}
function Dims([string]$f) { ID -ping -format '%wx%h' "${f}[0]" }
function AssertEq([string]$what, $got, $want) {
    if ("$got" -ne "$want") { throw "${what}: expected '$want', got '$got'" }
}
function Record([string]$file, [string]$role, [string]$display, [string]$alpha, $frames) {
    $size = (Get-Item -LiteralPath $file).Length
    $script:manifest.Add(($file, $role, (Dims $file), $display, $alpha, $frames, $size -join "`t"))
}

# Master SEED WxH OUT : photo-like texture (fractal plasma + gaussian noise, so file sizes and decoder work
# are realistic) with an asymmetric white "F" on a black plate in the top-left corner.
function Master([int]$seed, [string]$size, [string]$out) {
    $w, $h = $size -split 'x' | ForEach-Object { [int]$_ }
    $u = [int][math]::Floor($h / 10)
    IM -seed $seed -size $size 'plasma:fractal' -attenuate 0.2 '+noise' Gaussian -depth 8 `
        -fill black -draw "rectangle $([int]($u/2)),$([int]($u/2)) $([int]($u*37/10)),$([int]($u*65/10))" `
        -fill white `
        -draw "rectangle $u,$u $([int]($u*16/10)),$($u*6)" `
        -draw "rectangle $u,$u $([int]($u*32/10)),$([int]($u*16/10))" `
        -draw "rectangle $u,$($u*3) $([int]($u*26/10)),$([int]($u*36/10))" `
        "miff:$out"
}

# Copy of a JPEG with a minimal EXIF APP1 (IFD0: Orientation=N) inserted right after SOI.
function Set-JpegOrientation([string]$in, [string]$out, [int]$n) {
    $src = [IO.File]::ReadAllBytes((Join-Path $PWD $in))
    $exif = [byte[]]@(
        0xFF,0xD8,                                           # SOI
        0xFF,0xE1,0x00,0x22, 0x45,0x78,0x69,0x66,0x00,0x00,  # APP1, length 34, "Exif\0\0"
        0x4D,0x4D,0x00,0x2A,0x00,0x00,0x00,0x08,             # TIFF header, big-endian, IFD0 at 8
        0x00,0x01, 0x01,0x12, 0x00,0x03, 0x00,0x00,0x00,0x01,# 1 entry: tag 0x0112, SHORT, count 1
        0x00,$n,0x00,0x00,                                   # value
        0x00,0x00,0x00,0x00)                                 # no next IFD
    $dst = [byte[]]::new($exif.Length + $src.Length - 2)
    [Array]::Copy($exif, 0, $dst, 0, $exif.Length)
    [Array]::Copy($src, 2, $dst, $exif.Length, $src.Length - 2)
    [IO.File]::WriteAllBytes((Join-Path $PWD $out), $dst)
}
function Get-JpegOrientation([string]$f) {   # own parser: byte 31 of the file (see layout above)
    $b = [byte[]]::new(32)
    $fs = [IO.File]::OpenRead((Join-Path $PWD $f)); try { [void]$fs.Read($b, 0, 32) } finally { $fs.Dispose() }
    [int]$b[31]
}
function Get-PngHeader([string]$f) {          # "W H COLORTYPE" straight from IHDR, no decoder involved
    $b = [byte[]]::new(26)
    $fs = [IO.File]::OpenRead((Join-Path $PWD $f)); try { [void]$fs.Read($b, 0, 26) } finally { $fs.Dispose() }
    $w = [uint32]$b[16] * 16777216 + $b[17] * 65536 + $b[18] * 256 + $b[19]
    $h = [uint32]$b[20] * 16777216 + $b[21] * 65536 + $b[22] * 256 + $b[23]
    "$w $h $($b[25])"
}

# PNG "decompression bomb": tiny file, huge pixel dimensions. 8-bit RGB, solid black, filter 0 on every row;
# the zlib stream is produced row by row, so memory stays small. Hand-assembled because ImageMagick cannot be
# asked to hold 30000x30000 pixels.
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.IO.Compression;

public static class BombPng
{
    static readonly uint[] Table = MakeTable();
    static uint[] MakeTable()
    {
        uint[] t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }
    static uint Crc(byte[] type, byte[] data)
    {
        uint c = 0xFFFFFFFFu;
        foreach (byte b in type) c = Table[(c ^ b) & 0xFF] ^ (c >> 8);
        foreach (byte b in data) c = Table[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
    static void U32(Stream s, uint v)
    {
        s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v);
    }
    static void Chunk(Stream s, string type, byte[] data)
    {
        byte[] t = System.Text.Encoding.ASCII.GetBytes(type);
        U32(s, (uint)data.Length); s.Write(t, 0, 4); s.Write(data, 0, data.Length); U32(s, Crc(t, data));
    }
    public static void Write(string path, int side)
    {
        byte[] ihdr;
        using (MemoryStream m = new MemoryStream())
        {
            U32(m, (uint)side); U32(m, (uint)side);
            m.Write(new byte[] { 8, 2, 0, 0, 0 }, 0, 5);
            ihdr = m.ToArray();
        }
        byte[] idat;
        using (MemoryStream m = new MemoryStream())
        {
            using (ZLibStream z = new ZLibStream(m, CompressionLevel.SmallestSize, true))
            {
                byte[] row = new byte[side * 3 + 1];   // filter byte 0 + black pixels
                for (int y = 0; y < side; y++) z.Write(row, 0, row.Length);
            }
            idat = m.ToArray();
        }
        using (FileStream f = File.Create(path))
        {
            f.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
            Chunk(f, "IHDR", ihdr);
            Chunk(f, "IDAT", idat);
            Chunk(f, "IEND", new byte[0]);
        }
    }
}
'@

# --- start -------------------------------------------------------------------------------------
Push-Location $OutDir
try {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
    New-Item -ItemType Directory $work | Out-Null
    $manifest = [System.Collections.Generic.List[string]]::new()
    $manifest.Add(('file', 'role', 'stored_wxh', 'display_wxh', 'alpha', 'frames', 'bytes' -join "`t"))
    $orientName = @{ 1 = 'TopLeft'; 3 = 'BottomRight'; 6 = 'RightTop'; 8 = 'LeftBottom' }

    # 1. JPEG 12 MP with EXIF orientation 1/3/6/8. Stored size is always 4000x3000 (like a camera). Stored pixels are
    #    pre-rotated so that after a CORRECT orientation fix every file shows the same upright "F":
    #    1, 3 -> landscape 4000x3000; 6, 8 -> portrait 3000x4000 (width/height swap).
    Write-Host '[1/9] JPEG 12 MP, EXIF orientation 1/3/6/8'
    Master 20261201 4000x3000 "$work/L.miff"
    Master 20261202 3000x4000 "$work/P.miff"
    foreach ($o in 1, 3, 6, 8) {
        switch ($o) {
            1 { $src = "$work/L.miff"; $rot = @('+repage');          $disp = '4000x3000' }
            3 { $src = "$work/L.miff"; $rot = @('-rotate', '180');   $disp = '4000x3000' }
            6 { $src = "$work/P.miff"; $rot = @('-rotate', '-90');   $disp = '3000x4000' }  # tag 6 = display rotated 90 CW, store 90 CCW
            8 { $src = "$work/P.miff"; $rot = @('-rotate', '90');    $disp = '3000x4000' }  # tag 8 = display rotated 90 CCW, store 90 CW
        }
        $f = "jpeg-12mp-orient-$o.jpg"
        IM $src @rot -strip -quality 90 -sampling-factor 4:2:0 "jpg:$work/raw.jpg"
        Set-JpegOrientation "$work/raw.jpg" $f $o
        AssertEq "$f stored size" (Dims $f) '4000x3000'
        AssertEq "$f EXIF (own parser)" (Get-JpegOrientation $f) $o
        AssertEq "$f EXIF (ImageMagick)" (ID -ping -format '%[orientation]' "${f}[0]") $orientName[$o]
        Record $f "jpeg-12mp-orient-$o" $disp 'no' 1
    }

    # 2. JPEG 50 MP
    Write-Host '[2/9] JPEG 50 MP (8192x6144)'
    Master 20261203 8192x6144 "$work/XL.miff"
    IM "$work/XL.miff" -strip -quality 90 -sampling-factor 4:2:0 "jpg:$work/raw.jpg"
    Set-JpegOrientation "$work/raw.jpg" 'jpeg-50mp.jpg' 1
    AssertEq 'jpeg-50mp.jpg stored size' (Dims 'jpeg-50mp.jpg') '8192x6144'
    Record 'jpeg-50mp.jpg' 'jpeg-50mp' '8192x6144' 'no' 1
    Remove-Item "$work/XL.miff"

    # 3. PNG with and without transparency. Alpha: five vertical bands with alpha 100/75/50/25/0 % (drawn on a
    #    transparent canvas, then DstIn onto the texture: identical semantics in ImageMagick 6 and 7).
    Write-Host '[3/9] PNG with and without alpha (3000x2000)'
    Master 20261204 3000x2000 "$work/T.miff"
    $w = 3000; $h = 2000
    $mask = @('-size', "${w}x${h}", 'xc:none')
    $i = 0
    foreach ($a in '1.00', '0.75', '0.50', '0.25', '0.00') {
        $mask += @('-fill', "rgba(0,0,0,$a)", '-draw', "rectangle $([int]($w*$i/5)),0 $([int]($w*($i+1)/5 - 1)),$($h-1)")
        $i++
    }
    IM @mask "miff:$work/mask.miff"
    IM "$work/T.miff" -alpha set "$work/mask.miff" -compose DstIn -composite -strip 'png32:png-alpha.png'
    IM "$work/T.miff" -alpha off -strip 'png24:png-opaque.png'
    AssertEq 'png-alpha.png color type'  ((Get-PngHeader 'png-alpha.png')  -split ' ')[2] 6
    AssertEq 'png-opaque.png color type' ((Get-PngHeader 'png-opaque.png') -split ' ')[2] 2
    AssertEq 'png-alpha.png has partial transparency' ((ID -format '%[opaque]' 'png-alpha.png').ToLowerInvariant()) 'false'
    AssertEq 'png-opaque.png is opaque'               ((ID -format '%[opaque]' 'png-opaque.png').ToLowerInvariant()) 'true'
    Record 'png-alpha.png' 'png-alpha' '3000x2000' 'yes' 1
    Record 'png-opaque.png' 'png-opaque' '3000x2000' 'no' 1

    # 4. WebP, 5. animated GIF (3 frames), 6. BMP
    Write-Host '[4/9] WebP 12 MP'
    IM "$work/L.miff" -quality 80 'webp:webp-12mp.webp'
    AssertEq 'webp-12mp.webp stored size' (Dims 'webp-12mp.webp') '4000x3000'
    Record 'webp-12mp.webp' 'webp' '4000x3000' 'no' 1

    Write-Host '[5/9] GIF animated, 3 frames'
    foreach ($n in 1, 2, 3) { Master (20261210 + $n) 640x480 "$work/g$n.miff" }
    IM "$work/g1.miff" "$work/g2.miff" "$work/g3.miff" '+repage' -delay 50 -loop 0 'gif:gif-animated-3-frames.gif'
    AssertEq 'gif frame count' ((ID -format '%n,' 'gif-animated-3-frames.gif') -split ',')[0] 3
    Record 'gif-animated-3-frames.gif' 'gif-animated' '640x480' 'no' 3

    Write-Host '[6/9] BMP 24-bit (2000x1500)'
    IM "$work/L.miff" -resize '2000x1500!' 'bmp3:bmp-24bit.bmp'
    AssertEq 'bmp-24bit.bmp stored size' (Dims 'bmp-24bit.bmp') '2000x1500'
    Record 'bmp-24bit.bmp' 'bmp' '2000x1500' 'no' 1

    # 7. HEIC (owner files, task 6.0)
    Write-Host "[7/9] HEIC (copied from $HeicDir)"
    foreach ($s in $heicSrc) {
        Copy-Item -LiteralPath $s.FullName -Destination $s.Name -Force
        $manifest.Add(($s.Name, 'heic-owner', '?', '?', '?', 1, $s.Length -join "`t"))
    }

    # 8. Truncated JPEG and a text file named .jpg
    Write-Host '[8/9] truncated JPEG, text file .jpg'
    $full = [IO.File]::ReadAllBytes((Join-Path $PWD 'jpeg-12mp-orient-1.jpg'))
    $half = [int][math]::Floor($full.Length / 2)
    [IO.File]::WriteAllBytes((Join-Path $PWD 'jpeg-truncated.jpg'), $full[0..($half - 1)])
    AssertEq 'jpeg-truncated.jpg size' (Get-Item 'jpeg-truncated.jpg').Length $half
    [IO.File]::WriteAllBytes((Join-Path $PWD 'not-an-image.jpg'), [Text.UTF8Encoding]::new($false).GetBytes('Це текст, а не зображення.'))
    $manifest.Add(('jpeg-truncated.jpg', 'jpeg-truncated', '4000x3000 (header only)', '-', 'no', 1, $half -join "`t"))
    $manifest.Add(('not-an-image.jpg', 'text-as-jpg', '-', '-', 'no', 0, (Get-Item 'not-an-image.jpg').Length -join "`t"))

    # 9. PNG bomb
    Write-Host "[9/9] PNG bomb ${BombSide}x${BombSide} (takes a while)"
    [BombPng]::Write((Join-Path $PWD 'png-bomb.png'), $BombSide)
    $bh = (Get-PngHeader 'png-bomb.png') -split ' '
    AssertEq 'png-bomb.png dimensions' "$($bh[0])x$($bh[1]),$($bh[2])" "${BombSide}x${BombSide},2"
    $bombSize = (Get-Item 'png-bomb.png').Length
    if ($bombSize -ge 5000000) { throw "png-bomb.png is not small ($bombSize bytes)" }
    $manifest.Add(('png-bomb.png', 'png-bomb', "${BombSide}x${BombSide}", "${BombSide}x${BombSide}", 'no', 1, $bombSize -join "`t"))

    # manifest and checksums (for `sha256sum -c` after copying to the server, task 6.1.2)
    $lf = "`n"
    [IO.File]::WriteAllText((Join-Path $PWD 'manifest.tsv'), (($manifest -join $lf) + $lf), [Text.UTF8Encoding]::new($false))
    $files = Get-ChildItem -File | Where-Object { $_.Extension -in '.jpg', '.png', '.webp', '.gif', '.bmp', '.heic' } | Sort-Object { $_.Name }
    $sums = foreach ($f in $files) { '{0}  {1}' -f (Get-FileHash -Algorithm SHA256 -LiteralPath $f.FullName).Hash.ToLowerInvariant(), $f.Name }
    [IO.File]::WriteAllText((Join-Path $PWD 'SHA256SUMS'), (($sums -join $lf) + $lf), [Text.UTF8Encoding]::new($false))

    $mb = [math]::Round((($files | Measure-Object Length -Sum).Sum) / 1MB)
    Write-Host ''
    Write-Host "Corpus ready in $OutDir ($($files.Count) files, $mb MB); manifest.tsv and SHA256SUMS written."
    $manifest | ForEach-Object { $_ -replace "`t", '  ' }
}
finally {
    Pop-Location
    Remove-Item -Recurse -Force (Join-Path $OutDir $work) -ErrorAction SilentlyContinue
}
