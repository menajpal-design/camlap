"""Generate a synthetic offset-CropBox PDF and independently check the native raster (Pillow to verify)."""
import hashlib
import pathlib
import sys

# 600x800 MediaBox, CropBox [90 210 450 470]. Marker bounds in actual PDF coordinates.
CROP = (90, 210, 450, 470)
MARKERS = (
    ("red", (102, 432, 134, 459), (1, 0, 0)),
    ("yellow", (405, 432, 438, 459), (1, 1, 0)),
    ("blue", (102, 220, 134, 249), (0, 0, 1)),
    ("green", (405, 220, 438, 249), (0, 1, 0)),
)
OUTSIDE = ((16, 220, 50, 440), (510, 220, 550, 440), (210, 570, 265, 620))
ANNOT = (220, 303, 270, 342)


def encode_fixture():
    def commands(rect, color):
        l, b, r, t = rect
        return f"{color[0]} {color[1]} {color[2]} rg {l} {b} {r-l} {t-b} re f\n"
    page_content = "".join(commands(rect, color) for _, rect, color in MARKERS)
    page_content += "".join(commands(rect, (1, 0, 1)) for rect in OUTSIDE)
    annotation_stream = b"0 1 1 rg 0 0 50 39 re f\n"
    def stream(data, extra=""):
        return f"<< /Length {len(data)} {extra} >>\nstream\n".encode() + data + b"endstream"
    objects = [
        b"<< /Type /Catalog /Pages 2 0 R >>",
        b"<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
        b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /CropBox [90 210 450 470] "
        b"/Resources << >> /Contents 4 0 R /Annots [5 0 R] >>",
        stream(page_content.encode()),
        b"<< /Type /Annot /Subtype /Square /Rect [220 303 270 342] /F 4 /AP << /N 6 0 R >> >>",
        stream(annotation_stream, "/Type /XObject /Subtype /Form /BBox [0 0 50 39] /Resources << >>"),
    ]
    pdf = bytearray(b"%PDF-1.6\n")
    offsets = [0]
    for i, obj in enumerate(objects, 1):
        offsets.append(len(pdf))
        pdf += f"{i} 0 obj\n".encode() + obj + b"\nendobj\n"
    xref = len(pdf)
    pdf += f"xref\n0 {len(offsets)}\n0000000000 65535 f \n".encode()
    for offset in offsets[1:]:
        pdf += f"{offset:010} 00000 n \n".encode()
    pdf += f"trailer\n<< /Size {len(offsets)} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n".encode()
    return pdf


def confirm_image(path, fixture):
    from PIL import Image
    expected_source = hashlib.sha256(encode_fixture()).hexdigest()
    assert hashlib.sha256(fixture.read_bytes()).hexdigest() == expected_source, "Fixture source bytes changed"
    with Image.open(path) as png:
        assert png.format == "PNG"
        png.verify()
    im = Image.open(path).convert("RGB")
    w, h = im.size
    l, b, r, t = CROP
    assert 1 <= w <= 960 and 1 <= h <= 960
    assert abs(w / h - (r - l) / (t - b)) < 0.007, f"Raster uses wrong page ratio: {w}×{h}"

    def matches(value, expected):
        # Integer primaries are robust to modest ICC and antialias differences.
        return all(component > 210 if high else component < 60 for component, high in zip(value, expected))

    px = im.load()
    for name, (x1, y1, x2, y2), color in MARKERS:
        bounds = ((x1 - l) / (r - l) * w, (t - y2) / (t - b) * h,
                  (x2 - l) / (r - l) * w, (t - y1) / (t - b) * h)
        points = [(x, y) for y in range(h) for x in range(w) if matches(px[x, y], color)]
        assert points, f"{name} witness missing"
        min_x, max_x = min(q[0] for q in points), max(q[0] for q in points)
        min_y, max_y = min(q[1] for q in points), max(q[1] for q in points)
        assert all(abs(p - expected) <= 3 for p, expected in zip((min_x, min_y, max_x + 1, max_y + 1), bounds)), (
            name, (min_x, min_y, max_x + 1, max_y + 1), bounds)
    assert not any(matches(value, (1, 0, 1)) for value in im.getdata()), "Outside-media witnesses leaked inside crop"
    al, ab, ar, at = ANNOT
    ax = int(w * ((al + ar) / 2 - l) / (r - l)); ay = int(h * (t - (ab + at) / 2) / (t - b))
    annotation_pixel = im.getpixel((ax, ay))
    if matches(annotation_pixel, (0, 1, 1)):
        annots = "visible"
    elif matches(annotation_pixel, (1, 1, 1)):
        annots = "not visible"
    else:
        raise AssertionError(f"Unexpected annotation-center pixel: {annotation_pixel}")
    print(f"{w}×{h}: exact offset CropBox witnesses; clipped outer content; source SHA {expected_source}")
    print(f"Existing cyan appearance annotation: {annots} (observation, not a release gate)")


if sys.argv[1] == "make":
    pathlib.Path(sys.argv[2]).write_bytes(encode_fixture())
elif sys.argv[1] == "verify":
    confirm_image(pathlib.Path(sys.argv[3]), pathlib.Path(sys.argv[2]))
else:
    raise SystemExit("witness.py make fixture.pdf | verify fixture.pdf native.png")
