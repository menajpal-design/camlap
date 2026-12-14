#!/bin/sh
set -eu
here=$(CDPATH='' cd -- "$(dirname -- "$0")" && pwd)
android=$(CDPATH='' cd -- "$here/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT HUP INT TERM
src="$android/app/src/main/java/com/camlab/studio"
javac -encoding UTF-8 -d "$work" "$src/PassportImageFile.java" "$here/PassportImageFileTest.java"
java -Djava.awt.headless=true -cp "$work" com.camlab.studio.PassportImageFileTest "$work"
python3 - "$work" <<'PY'
from pathlib import Path
import sys
from PIL import Image
work = Path(sys.argv[1])
for filename, fmt, dpi in [("photo.png","PNG",300),("photo.jpg","JPEG",300),
                           ("density72.jpg","JPEG",72),("density600.png","PNG",600)]:
    with Image.open(work / filename) as image:
        assert image.size == (444, 594) and image.format == fmt, (filename, image.size, image.format)
        assert all(abs(value - dpi) < .015 for value in image.info["dpi"]), (filename, image.info)
        image.load()
assert (work / "photo.jpg").stat().st_size <= 100 * 1024
print("Independent Pillow confirmed PNG/JPEG dimensions, 72/300/600 density and final KiB")
PY
