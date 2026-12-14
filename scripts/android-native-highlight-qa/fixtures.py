"""Synthetic witness, independent PDF parser. No user records."""
import hashlib
import json
from pathlib import Path
import sys
import fitz


def make(folder):
    doc = fitz.open()
    for i in range(2):
        p = doc.new_page(width=320, height=420)
        p.insert_text((40, 120), f"Searchable sample page number {i+1}; Code 21-AC", fontsize=12)
        p.draw_rect(fitz.Rect(220, 280, 269, 322), color=(.4, .1, .2), fill=(.2, .8, .7))
        p.add_text_annot((220, 155), f"independent prior note {i+1}")
    doc.save(folder / "synthetic.pdf")


def check(folder):
    src = folder / "synthetic.pdf"
    copy = folder / "highlight-copy.pdf"
    unchanged = folder / "roundtrip-source.pdf"
    sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest()
    assert sha(src) == sha(unchanged), "Source bytes changed"
    with fitz.open(src) as baseline, fitz.open(copy) as revised:
        assert len(baseline) == len(revised) == 2
        rect = None
        results = []
        for i in range(2):
            p, q = baseline[i], revised[i]
            assert p.rect == q.rect and p.mediabox == q.mediabox and p.cropbox == q.cropbox
            assert p.rotation == q.rotation and p.get_text() == q.get_text()
            assert p.get_text().strip()
            assert p.read_contents() == q.read_contents(), f"Decoded page content changed: {i}"
            notes = [a.info.get("content") for a in q.annots() if a.type[1] == "Text"]
            assert notes == [f"independent prior note {i+1}"]
            highlights = [a for a in q.annots() if a.type[1] == "Highlight"]
            assert len(highlights) == i, "Native highlight missing, duplicated or on wrong page"
            before, after = p.get_pixmap(alpha=False), q.get_pixmap(alpha=False)
            if i == 0:
                assert before.samples == after.samples, "Unchanged page pixels changed"
                continue
            annotation = highlights[0]
            point_sets = annotation.vertices
            assert len(point_sets) == 4, "No native /QuadPoints geometry"
            bounds = fitz.Rect(min(v[0] for v in point_sets), min(v[1] for v in point_sets),
                               max(v[0] for v in point_sets), max(v[1] for v in point_sets))
            rect = [round(v, 2) for v in bounds]
            expected = [48,71,168,92]
            flipped = [48,328,168,349]
            same = lambda a: all(abs(x-y) < 2 for x,y in zip(a, rect))
            assert same(expected) or same(flipped), f"Unknown annotation coordinate conversion: {rect}"
            x, y = 100, round((bounds.y0+bounds.y1)/2)
            pix = after.pixel(x,y)
            ref = before.pixel(x,y)
            assert ref == (255,255,255) and pix[0] >= 200 and pix[1] >= 200 and pix[2] < 210, (ref,pix)
            results.append({"orientation": "page-top-left" if same(expected) else "lower-origin",
                            "quad_bounds": rect, "rendered_pixel": pix,
                            "decoded_contents": "unchanged", "source_sha256": sha(src)})
        print(json.dumps(results))


if __name__ == "__main__":
    command, root = sys.argv[1:]
    folder = Path(root)
    if command == "make":
        folder.mkdir(parents=True, exist_ok=True)
        make(folder)
    elif command == "check":
        check(folder)
    else:
        raise SystemExit("expected make or check")
