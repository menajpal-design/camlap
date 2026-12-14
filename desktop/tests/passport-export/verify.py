"""Independent synthetic density/size checks. Pillow is a QA dependency only."""
import sys
from pathlib import Path
from PIL import Image

mode, folder = sys.argv[1], Path(sys.argv[2])
folder.mkdir(parents=True, exist_ok=True)

def verify(name, size, dpi, fmt):
    with Image.open(folder / name) as image:
        assert image.format == fmt and image.size == size
        density = image.info.get("dpi")
        assert density and all(abs(value - dpi) <= .025 for value in density), (name, density)
        image.load()
        return image.getpixel((image.width // 2, image.height * 4 // 5))

if mode == "make":
    im = Image.new("RGB", (20, 30), (23, 104, 195))
    im.save(folder / "base.png", dpi=(96, 96))
    im.save(folder / "base.jpg", dpi=(96, 96))
    path = folder / "base.jpg"
    raw = path.read_bytes()
    assert raw[2:4] == b"\xff\xe0"
    path.write_bytes(raw[:2] + raw[4 + int.from_bytes(raw[4:6], "big"):])
elif mode == "metadata":
    assert verify("metadata.png", (20, 30), 600, "PNG") == (23, 104, 195)
    old = Image.open(folder / "base.jpg")
    assert verify("metadata.jpg", (20, 30), 72, "JPEG") == old.getpixel((10, 24))
    print("Independent density: PNG pHYs and JPEG JFIF insertion; exact decoded pixels unchanged.")
elif mode == "native":
    blue = verify("native-600.png", (827, 1063), 600, "PNG")
    assert blue[:3] == (41, 112, 203), blue
    jpg = verify("native-600-capped.jpg", (827, 1063), 600, "JPEG")
    assert all(abs(a-b) < 9 for a, b in zip(jpg[:3], blue[:3])), jpg
    verify("native-72.jpg", (99, 128), 72, "JPEG")
    cap = int((folder / "cap.txt").read_text())
    actual = (folder / "native-600-capped.jpg").stat().st_size
    assert actual <= cap * 1024
    print(f"Native PNG/JPEG independently decoded; exact JPEG ceiling {actual} <= {cap*1024} bytes; expected color and dimensions preserved.")
else:
    raise SystemExit("expected make / metadata / native")
