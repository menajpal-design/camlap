#!/usr/bin/env python3
"""Generate a fixed, synthetic A4 printer control (no app data or dependencies)."""
from pathlib import Path
from decimal import Decimal as D
import argparse

W, H = 297, 210


def pt(mm):
    return format(D(str(mm)) * 72 / D("25.4"), ".8f")


def ary(*mm):
    return " ".join(map(pt, mm))


def pdf():
    ops = ["0 g 0 G 0.4 w"]

    def line(x, y, end_x, end_y):
        ops.append(f"{ary(x, H-y)} m {ary(end_x, H-end_y)} l S")

    def rect(x, y, w, h):
        ops.append(f"{ary(x, H-y-h, w, h)} re S")

    def label(x, y, title, size=10):
        safe = title.replace("\\", "\\\\").replace("(", "\\(").replace(")", "\\)")
        ops.append(f"BT /F1 {size} Tf 1 0 0 1 {ary(x, H-y)} Tm ({safe}) Tj ET")

    label(15, 17, "CAM LAB QA   |   A4 LANDSCAPE PRINTER CONTROL", 14)
    label(15, 24, "Synthetic outlines only. A4, landscape, Actual size / 100%. Disable Fit and borderless expansion.")
    line(48.5, 39, 248.5, 39)
    for x in (48.5, 248.5):
        line(x, 36, x, 42)
    label(129, 35, "200 mm (tick to tick)")
    line(28, 54, 28, 154)
    for y in (54, 154):
        line(25, y, 31, y)
    label(16, 106, "100 mm")
    pw, ph, gap = D("37.592"), D("50.292"), D("5")
    x0 = (W - 4 * pw - 3 * gap) / 2
    for i in range(4):
        x = x0 + i * (pw + gap)
        rect(x, 74, pw, ph)
        label(x + 3, 82, f"PORTRAIT {i+1}")
        label(x + 3, 90, "1.48 x 1.98 in", 8)
    label(105, 130, "4 upright rectangles; all three gaps are 5 mm.")
    for x, side in ((D("59.9"), "FRONT"), (D("151.5"), "BACK")):
        rect(x, 142, D("85.60"), D("53.98"))
        label(x + 6, 158, f"SYNTHETIC ID-1   {side}")
        label(x + 6, 166, "85.60 x 53.98 mm")
    for x, y, dx, dy in ((10,10,1,1),(287,10,-1,1),(10,200,1,-1),(287,200,-1,-1)):
        line(x, y, x+4*dx, y)
        line(x, y, x, y+4*dy)
    label(84, 204, "Use the line centers; record both axes and all gaps separately.", 9)

    stream = ("\n".join(ops) + "\n").encode("ascii")
    objs = [
        b"<< /Type /Catalog /Pages 2 0 R /ViewerPreferences << /PrintScaling /None >> >>",
        b"<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
        (f"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {ary(W, H)}] /Contents 4 0 R "
         "/Resources << /Font << /F1 5 0 R >> >> >>").encode("ascii"),
        f"<< /Length {len(stream)} >>\nstream\n".encode("ascii") + stream + b"endstream",
        b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
    ]
    out = bytearray(b"%PDF-1.4\n")
    offsets = [0]
    for i, obj in enumerate(objs, 1):
        offsets.append(len(out))
        out.extend(f"{i} 0 obj\n".encode("ascii") + obj + b"\nendobj\n")
    xref = len(out)
    out.extend(f"xref\n0 {len(offsets)}\n0000000000 65535 f \n".encode("ascii"))
    for n in offsets[1:]:
        out.extend(f"{n:010} 00000 n \n".encode("ascii"))
    out.extend(f"trailer\n<< /Size {len(offsets)} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n".encode("ascii"))
    return out


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path, help="New PDF; existing files are never overwritten.")
    args = parser.parse_args()
    with args.output.open("xb") as f:
        f.write(pdf())
