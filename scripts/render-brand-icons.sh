#!/usr/bin/env bash
# Rebuild the committed Cam Lab images from the original SVG. Requires Inkscape and ImageMagick 7.
set -euo pipefail
cd "$(dirname "$0")/.."
res=android/app/src/main/res
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
inkscape design/camlab-mark.svg --export-filename="$tmp/base.png"
render() { magick "$tmp/base.png" -resize "$1x$1" -strip "PNG32:$2"; }
render 512 assets/camlab_icon.png
render 192 assets/camlab_icon_192.png
render 256 desktop/camlab_icon.png
render 256 "$res/drawable/ic_camlab_logo.png"
for item in mdpi:48 hdpi:72 xhdpi:96 xxhdpi:144 xxxhdpi:192; do
  render "${item#*:}" "$res/mipmap-${item%:*}/ic_launcher.png"
done
# Adaptive launchers use the same artwork with extra breathing room for system masks.
sed '/id="surface"/d' design/camlab-mark.svg > "$tmp/foreground.svg"
inkscape "$tmp/foreground.svg" --export-filename="$tmp/foreground.png"
magick "$tmp/foreground.png" -background none -resize 372x372 -gravity center -extent 432x432 -strip "PNG32:$res/drawable/ic_camlab_foreground.png"
magick -size 192x192 xc:none -fill white -draw 'circle 96,96 96,1' "$tmp/circle.png"
magick "$res/mipmap-xxxhdpi/ic_launcher.png" "$tmp/circle.png" -alpha off -compose CopyOpacity -composite -strip "PNG32:$res/mipmap-xxxhdpi/ic_launcher_round.png"
magick "$tmp/base.png" -define icon:auto-resize=256,128,64,48,32,24,16 desktop/camlab.ico
