#!/usr/bin/env python3
"""Independently verify the geometry of the synthetic control with PyMuPDF 1.26.6."""
import math
import sys
import pymupdf


def require(ok, why):
    if not ok:
        raise SystemExit(why)


SCALE = 25.4 / 72
with pymupdf.open(sys.argv[1]) as document:
    require(len(document) == 1, "Expected one page")
    page = document[0]
    def near(actual, expected):
        return math.isclose(actual * SCALE, expected, abs_tol=0.002)
    require(near(page.rect.width, 297) and near(page.rect.height, 210) and page.rotation == 0, "Wrong A4 MediaBox")
    require(document.xref_get_key(document.pdf_catalog(), "ViewerPreferences/PrintScaling")[1] == "/None",
            "PDF reader hint is not Actual Size")
    paths = [item for drawing in page.get_drawings() for item in drawing["items"]]
    rectangles = [item[1] for item in paths if item[0] == "re"]
    lines = [(item[1], item[2]) for item in paths if item[0] == "l"]
    require(len(rectangles) == 6, "Expected six vector rectangles")
    portraits, ids = rectangles[:4], rectangles[4:]
    require(all(near(r.width, 37.592) and near(r.height, 50.292) and near(r.y0, 74) for r in portraits),
            "Portrait size/orientation/row differs")
    require(all(near(b.x0-a.x1, 5) for a, b in zip(portraits, portraits[1:])), "Gaps differ")
    require(near(portraits[0].x0, (297 - 4 * 37.592 - 15) / 2), "Portrait row off-center")
    require(all(near(r.width, 85.60) and near(r.height, 53.98) for r in ids), "Wrong ID-1 size")
    require(any(near(b.x-a.x, 200) and near(b.y-a.y, 0) for a, b in lines), "Missing horizontal control")
    require(any(near(b.y-a.y, 100) and near(b.x-a.x, 0) for a, b in lines), "Missing vertical control")
    require(len(lines) == 14, "Expected the controls, ticks and four clearance marks")
    pix = page.get_pixmap(dpi=150, alpha=False)
    require(1753 <= pix.width <= 1755 and 1240 <= pix.height <= 1242, "Unexpected render dimensions")
    require("SYNTHETIC ID-1" in page.get_text() and not document.is_encrypted, "Unexpected control content")
print("Vector A4, 200 mm x 100 mm controls, four upright 37.592 x 50.292 mm portraits with 5 mm gaps, and two ID-1 outlines verified digitally.")
