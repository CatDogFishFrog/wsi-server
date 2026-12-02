#!/usr/bin/env bash
# Image corpus for the stage-6 spike (IMG-2). One-off dev tool, NOT part of the product.
#
# Usage:  bash tools/images/make-corpus.sh [OUT_DIR]
#   OUT_DIR   default: tools/images/corpus (git-ignored: the corpus is large, never commit it)
# Env:
#   HEIC_DIR  where the owner-provided *.heic files live (default: tests/Wsi.Tests/assets/images)
#   BOMB_SIDE side of the square "decompression bomb" PNG in pixels (default: 30000)
#
# Needs: bash, ImageMagick (`magick` v7 or `convert` v6 with png/jpeg/webp/gif/bmp), GNU gzip,
#        od, head, tail, wc, sha256sum (or shasum). Runs on Linux, WSL and Git Bash.
# Output is deterministic for a given ImageMagick build (fixed -seed); every generated file is
# verified after writing and the script stops on the first mismatch.
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/../.." && pwd)"
OUT_DIR="${1:-$SCRIPT_DIR/corpus}"
HEIC_DIR="${HEIC_DIR:-$REPO_ROOT/tests/Wsi.Tests/assets/images}"
BOMB_SIDE="${BOMB_SIDE:-30000}"

die() { echo "make-corpus: $*" >&2; exit 1; }

# --- tools -------------------------------------------------------------------------------------
if command -v magick >/dev/null 2>&1; then
  IM=(magick); ID=(magick identify)
elif command -v convert >/dev/null 2>&1 && convert -version 2>/dev/null | grep -q ImageMagick; then
  IM=(convert); ID=(identify)    # ImageMagick 6 (on Windows `convert` is a system tool: only `magick` counts there)
else
  die "ImageMagick not found (need 'magick' v7 or 'convert' v6)"
fi
for t in gzip od head tail wc; do command -v "$t" >/dev/null 2>&1 || die "'$t' not found"; done
if command -v sha256sum >/dev/null 2>&1; then SHA=(sha256sum)
elif command -v shasum >/dev/null 2>&1; then SHA=(shasum -a 256)
else die "sha256sum/shasum not found"; fi

mkdir -p "$OUT_DIR"
OUT_DIR="$(cd "$OUT_DIR" && pwd)"
cd "$OUT_DIR"                      # every ImageMagick path below is relative: no MSYS path-conversion surprises
WORK=".work"
rm -rf "$WORK"; mkdir "$WORK"
trap 'rm -rf "$OUT_DIR/$WORK"' EXIT

shopt -s nullglob
heic_src=("$HEIC_DIR"/*.heic)
[ "${#heic_src[@]}" -gt 0 ] || die "no *.heic in '$HEIC_DIR' (task 6.0: owner files are required)"

: > manifest.tsv
printf 'file\trole\tstored_wxh\tdisplay_wxh\talpha\tframes\tbytes\n' >> manifest.tsv

# --- helpers -----------------------------------------------------------------------------------
fsize() { wc -c < "$1" | tr -d ' '; }

# be32 N -> 4 raw bytes, big-endian
be32() {
  local n=$1
  printf "$(printf '\\x%02x\\x%02x\\x%02x\\x%02x' $(( (n >> 24) & 255 )) $(( (n >> 16) & 255 )) $(( (n >> 8) & 255 )) $(( n & 255 )))"
}

# crc32_be FILE -> 4 raw bytes: CRC-32 of FILE (same polynomial as PNG), taken from the gzip trailer
crc32_be() {
  local h
  h="$(gzip -c -n "$1" | tail -c 8 | head -c 4 | od -An -v -tx1 | tr -d ' \n')"   # CRC is stored little-endian
  printf "\\x${h:6:2}\\x${h:4:2}\\x${h:2:2}\\x${h:0:2}"
}

# png_header FILE -> "W H COLORTYPE" read straight from IHDR (no decoder involved)
png_header() {
  local b c
  b=( $(od -An -v -tu1 -j16 -N8 "$1") )
  c="$(od -An -v -tu1 -j25 -N1 "$1" | tr -d ' ')"
  echo $(( b[0]*16777216 + b[1]*65536 + b[2]*256 + b[3] )) $(( b[4]*16777216 + b[5]*65536 + b[6]*256 + b[7] )) "$c"
}

# dims FILE -> "WxH" (stored size, header only)
dims() { "${ID[@]}" -ping -format '%wx%h' "$1[0]"; }

assert_eq() { [ "$2" = "$3" ] || die "$1: expected '$3', got '$2'"; }

# record FILE ROLE DISPLAY_WXH ALPHA FRAMES  (stored size is measured, not assumed)
record() {
  printf '%s\t%s\t%s\t%s\t%s\t%s\t%s\n' "$1" "$2" "$(dims "$1")" "$3" "$4" "$5" "$(fsize "$1")" >> manifest.tsv
}

# master SEED WxH OUT.miff : photo-like texture (fractal plasma + gaussian noise, so JPEG/PNG sizes
# and decoder work are realistic) with an asymmetric white "F" on a black plate in the top-left corner.
master() {
  local seed=$1 w=${2%x*} h=${2#*x} out=$3 u
  u=$(( h / 10 ))
  "${IM[@]}" -seed "$seed" -size "${w}x${h}" plasma:fractal -attenuate 0.2 +noise Gaussian -depth 8 \
    -fill black -draw "rectangle $(( u/2 )),$(( u/2 )) $(( u*37/10 )),$(( u*65/10 ))" \
    -fill white \
    -draw "rectangle $u,$u $(( u*16/10 )),$(( u*6 ))" \
    -draw "rectangle $u,$u $(( u*32/10 )),$(( u*16/10 ))" \
    -draw "rectangle $u,$(( u*3 )) $(( u*26/10 )),$(( u*36/10 ))" \
    "miff:$out"
}

# jpeg_with_orientation IN OUT N : copy of IN with a minimal EXIF APP1 (IFD0: Orientation=N) right after SOI
jpeg_with_orientation() {
  local in=$1 out=$2 n=$3
  {
    printf '\xff\xd8'
    printf '\xff\xe1\x00\x22Exif\x00\x00'                       # APP1, length 34
    printf 'MM\x00\x2a\x00\x00\x00\x08'                         # TIFF header, big-endian, IFD0 at 8
    printf '\x00\x01\x01\x12\x00\x03\x00\x00\x00\x01'            # 1 entry: tag 0x0112, SHORT, count 1
    printf "\\x00\\x$(printf '%02x' "$n")\\x00\\x00"                   # value
    printf '\x00\x00\x00\x00'                                   # no next IFD
    tail -c +3 "$in"
  } > "$out"
}

jpeg_orientation_of() { od -An -v -tu1 -j31 -N1 "$1" | tr -d ' '; }

declare -A ORIENT_NAME=( [1]=TopLeft [3]=BottomRight [6]=RightTop [8]=LeftBottom )

# --- 1. JPEG 12 MP with EXIF orientation 1/3/6/8 ------------------------------------------------
# Stored size is always 4000x3000 (like a camera). The stored pixels are pre-rotated so that after a
# CORRECT orientation fix every file shows the same upright "F": 1, 3 -> landscape 4000x3000;
# 6, 8 -> portrait 3000x4000 (width/height swap).
echo "[1/9] JPEG 12 MP, EXIF orientation 1/3/6/8"
master 20261201 4000x3000 "$WORK/L.miff"
master 20261202 3000x4000 "$WORK/P.miff"
for o in 1 3 6 8; do
  case $o in
    1) src="$WORK/L.miff"; rot=(+repage);       disp=4000x3000 ;;
    3) src="$WORK/L.miff"; rot=(-rotate 180);   disp=4000x3000 ;;
    6) src="$WORK/P.miff"; rot=(-rotate -90);   disp=3000x4000 ;;   # tag 6 = display rotated 90 CW, so store 90 CCW
    8) src="$WORK/P.miff"; rot=(-rotate 90);    disp=3000x4000 ;;   # tag 8 = display rotated 90 CCW, so store 90 CW
  esac
  f="jpeg-12mp-orient-$o.jpg"
  "${IM[@]}" "$src" "${rot[@]}" -strip -quality 90 -sampling-factor 4:2:0 "jpg:$WORK/raw.jpg"
  jpeg_with_orientation "$WORK/raw.jpg" "$f" "$o"
  assert_eq "$f stored size" "$(dims "$f")" 4000x3000
  assert_eq "$f EXIF (own parser)" "$(jpeg_orientation_of "$f")" "$o"
  assert_eq "$f EXIF (ImageMagick)" "$("${ID[@]}" -ping -format '%[orientation]' "$f[0]")" "${ORIENT_NAME[$o]}"
  record "$f" "jpeg-12mp-orient-$o" "$disp" no 1
done

# --- 2. JPEG 50 MP ------------------------------------------------------------------------------
echo "[2/9] JPEG 50 MP (8192x6144)"
master 20261203 8192x6144 "$WORK/XL.miff"
"${IM[@]}" "$WORK/XL.miff" -strip -quality 90 -sampling-factor 4:2:0 "jpg:$WORK/raw.jpg"
jpeg_with_orientation "$WORK/raw.jpg" jpeg-50mp.jpg 1
assert_eq "jpeg-50mp.jpg stored size" "$(dims jpeg-50mp.jpg)" 8192x6144
record jpeg-50mp.jpg jpeg-50mp 8192x6144 no 1
rm -f "$WORK/XL.miff"

# --- 3. PNG with and without transparency ---------------------------------------------------------
# Alpha: five vertical bands with alpha 100/75/50/25/0 % (drawn on a transparent canvas, then DstIn
# onto the texture: identical semantics in ImageMagick 6 and 7).
echo "[3/9] PNG with and without alpha (3000x2000)"
master 20261204 3000x2000 "$WORK/T.miff"
w=3000; h=2000
mask=(-size "${w}x${h}" xc:none)
i=0
for a in 1.00 0.75 0.50 0.25 0.00; do
  mask+=(-fill "rgba(0,0,0,$a)" -draw "rectangle $(( w * i / 5 )),0 $(( w * (i + 1) / 5 - 1 )),$(( h - 1 ))")
  i=$(( i + 1 ))
done
"${IM[@]}" "${mask[@]}" "miff:$WORK/mask.miff"
"${IM[@]}" "$WORK/T.miff" -alpha set "$WORK/mask.miff" -compose DstIn -composite -strip "png32:png-alpha.png"
"${IM[@]}" "$WORK/T.miff" -alpha off -strip "png24:png-opaque.png"
read -r _ _ ct < <(png_header png-alpha.png);  assert_eq "png-alpha.png color type" "$ct" 6
read -r _ _ ct < <(png_header png-opaque.png); assert_eq "png-opaque.png color type" "$ct" 2
assert_eq "png-alpha.png has partial transparency" "$("${ID[@]}" -format '%[opaque]' png-alpha.png | tr 'A-Z' 'a-z')" false
assert_eq "png-opaque.png is opaque" "$("${ID[@]}" -format '%[opaque]' png-opaque.png | tr 'A-Z' 'a-z')" true
record png-alpha.png png-alpha 3000x2000 yes 1
record png-opaque.png png-opaque 3000x2000 no 1

# --- 4. WebP, 5. animated GIF (3 frames), 6. BMP -------------------------------------------------
echo "[4/9] WebP 12 MP"
"${IM[@]}" "$WORK/L.miff" -quality 80 webp:webp-12mp.webp
assert_eq "webp-12mp.webp stored size" "$(dims webp-12mp.webp)" 4000x3000
record webp-12mp.webp webp 4000x3000 no 1

echo "[5/9] GIF animated, 3 frames"
for n in 1 2 3; do
  master $(( 20261210 + n )) 640x480 "$WORK/g$n.miff"
done
"${IM[@]}" "$WORK/g1.miff" "$WORK/g2.miff" "$WORK/g3.miff" +repage -delay 50 -loop 0 gif:gif-animated-3-frames.gif
assert_eq "gif frame count" "$("${ID[@]}" -format '%n,' gif-animated-3-frames.gif | cut -d, -f1)" 3
record gif-animated-3-frames.gif gif-animated 640x480 no 3

echo "[6/9] BMP 24-bit (2000x1500)"
"${IM[@]}" "$WORK/L.miff" -resize 2000x1500! "bmp3:bmp-24bit.bmp"
assert_eq "bmp-24bit.bmp stored size" "$(dims bmp-24bit.bmp)" 2000x1500
record bmp-24bit.bmp bmp 2000x1500 no 1

# --- 7. HEIC (owner files, task 6.0) -------------------------------------------------------------
echo "[7/9] HEIC (copied from $HEIC_DIR)"
for src in "${heic_src[@]}"; do
  f="$(basename "$src")"
  cp "$src" "$f"
  printf '%s\t%s\t%s\t%s\t%s\t%s\t%s\n' "$f" heic-owner "?" "?" "?" 1 "$(fsize "$f")" >> manifest.tsv
done

# --- 8. Truncated JPEG and a text file named .jpg ------------------------------------------------
echo "[8/9] truncated JPEG, text file .jpg"
full="$(fsize jpeg-12mp-orient-1.jpg)"
head -c $(( full / 2 )) jpeg-12mp-orient-1.jpg > jpeg-truncated.jpg
assert_eq "jpeg-truncated.jpg size" "$(fsize jpeg-truncated.jpg)" $(( full / 2 ))
printf '%s' 'Це текст, а не зображення.' > not-an-image.jpg
printf '%s\t%s\t%s\t%s\t%s\t%s\t%s\n' jpeg-truncated.jpg jpeg-truncated "4000x3000 (header only)" "-" no 1 "$(fsize jpeg-truncated.jpg)" >> manifest.tsv
printf '%s\t%s\t%s\t%s\t%s\t%s\t%s\n' not-an-image.jpg text-as-jpg "-" "-" no 0 "$(fsize not-an-image.jpg)" >> manifest.tsv

# --- 9. PNG "decompression bomb": tiny file, huge pixel dimensions --------------------------------
# Hand-assembled (a decoder-side tool cannot be asked to hold 30000x30000 pixels): 8-bit RGB, solid black,
# filter 0 on every row. Raw size is H*(3W+1) bytes of zeros; deflate squeezes that ~1000:1. For an all-zero
# stream Adler-32 is simply (n mod 65521) << 16 | 1, and the chunk CRCs come from the gzip trailer.
echo "[9/9] PNG bomb ${BOMB_SIDE}x${BOMB_SIDE} (takes a while)"
total=$(( BOMB_SIDE * (BOMB_SIDE * 3 + 1) ))
head -c "$total" /dev/zero | gzip -9 -n -c > "$WORK/bomb.gz"
gz="$(fsize "$WORK/bomb.gz")"
{
  printf '\x78\xda'                                              # zlib header (32K window, best compression)
  tail -c +11 "$WORK/bomb.gz" | head -c $(( gz - 18 ))           # raw deflate = gzip minus 10-byte header and 8-byte trailer
  be32 $(( (total % 65521) * 65536 + 1 ))                        # Adler-32 of the zeros
} > "$WORK/zlib.bin"
{ printf 'IHDR'; be32 "$BOMB_SIDE"; be32 "$BOMB_SIDE"; printf '\x08\x02\x00\x00\x00'; } > "$WORK/ihdr.tmp"
{ printf 'IDAT'; cat "$WORK/zlib.bin"; } > "$WORK/idat.tmp"
{
  printf '\x89PNG\r\n\x1a\n'
  be32 13;                       cat "$WORK/ihdr.tmp"; crc32_be "$WORK/ihdr.tmp"
  be32 "$(fsize "$WORK/zlib.bin")"; cat "$WORK/idat.tmp"; crc32_be "$WORK/idat.tmp"
  be32 0;                        printf 'IEND\xae\x42\x60\x82'
} > png-bomb.png
read -r bw bh bc < <(png_header png-bomb.png)
assert_eq "png-bomb.png dimensions" "${bw}x${bh},$bc" "${BOMB_SIDE}x${BOMB_SIDE},2"
[ "$(fsize png-bomb.png)" -lt 5000000 ] || die "png-bomb.png is not small ($(fsize png-bomb.png) bytes)"
printf '%s\t%s\t%s\t%s\t%s\t%s\t%s\n' png-bomb.png png-bomb "${BOMB_SIDE}x${BOMB_SIDE}" "${BOMB_SIDE}x${BOMB_SIDE}" no 1 "$(fsize png-bomb.png)" >> manifest.tsv

# --- checksums (for `sha256sum -c` after copying to the server, task 6.1.2) ----------------------
files=(*.jpg *.png *.webp *.gif *.bmp *.heic)
"${SHA[@]}" "${files[@]}" > SHA256SUMS
echo
echo "Corpus ready in $OUT_DIR ($(( ${#files[@]} )) files, $(du -sh . | cut -f1)); manifest.tsv and SHA256SUMS written."
column -t -s $'\t' manifest.tsv 2>/dev/null || cat manifest.tsv
