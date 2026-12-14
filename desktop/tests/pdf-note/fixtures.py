"""Synthetic PDF generation and independent artifact assertions. Requires PyMuPDF."""
import pathlib
import sys
import fitz

folder = pathlib.Path(sys.argv[2])
folder.mkdir(parents=True, exist_ok=True)
source = folder / "source.pdf"
out = folder / "annotated.pdf"

if sys.argv[1] == "make":
    with fitz.open() as doc:
        for index in range(1, 3):
            page = doc.new_page(width=400, height=500)
            page.insert_text((40, 80), f"Editable search text page {index}")
            if index == 2:
                page.set_cropbox(fitz.Rect(10, 25, 380, 460))
                page.add_text_annot((60, 100), "existing note")
        doc.set_metadata({"title": "Source metadata"})
        doc.save(source)
    for mode, password in (("locked", "test-user"), ("owner-only", "")):
        with fitz.open(source) as doc:
            doc.save(folder / (mode + ".pdf"), encryption=fitz.PDF_ENCRYPT_AES_128,
                     owner_pw="owner-password", user_pw=password)
    for mode, field in (("form", fitz.PDF_WIDGET_TYPE_TEXT), ("signature-field", fitz.PDF_WIDGET_TYPE_SIGNATURE)):
        with fitz.open(source) as doc:
            page = doc[0]
            widget = fitz.Widget()
            widget.field_name = "Synthetic field"
            widget.field_type = field
            widget.rect = fitz.Rect(50, 120, 170, 145)
            page.add_widget(widget)
            doc.save(folder / (mode + ".pdf"))
    with fitz.open(source) as doc:
        xref = doc.get_new_xref()
        # Structural certification marker only. No real signature or private identity data.
        doc.update_object(xref, "<< /Type /Sig /ByteRange [0 16 40 10] /Contents <ABCDEF> >>")
        doc.xref_set_key(doc.pdf_catalog(), "Perms", f"<< /DocMDP {xref} 0 R >>")
        doc.save(folder / "cert-marker.pdf")
    with fitz.open(source) as doc:
        tree = int(doc.xref_get_key(doc.pdf_catalog(), "Pages")[1].split()[0])
        doc.xref_set_key(tree, "Rotate", "180")
        doc[0].set_rotation(90)
        xref = doc[1].xref
        original_object = doc.xref_object(xref, compressed=True)
        assert "/Rotate 0" in original_object
        doc.update_object(xref, original_object.replace("/Rotate 0", "", 1))
        doc.save(folder / "rotation-source.pdf")
        doc.xref_set_key(xref, "Rotate", "null")
        doc.save(folder / "ambiguous-rotation.pdf")
    with fitz.open(source) as doc:
        doc.xref_set_key(doc.pdf_catalog(), "OpenAction", "<< /S /JavaScript /JS () >>")
        doc.save(folder / "action-marker.pdf")
    with fitz.open(source) as doc:
        page = doc[1]
        page.insert_link({"kind": fitz.LINK_URI, "from": fitz.Rect(40, 100, 80, 112), "uri": "https://example.com"})
        page = doc.reload_page(page)
        link_xref = page.get_links()[0]["xref"]
        doc.xref_set_key(link_xref, "A", "<< /S /Launch /F (sample.txt) >>")
        doc.save(folder / "nested-action.pdf")
    with fitz.open(source) as doc:
        doc.xref_set_key(doc[1].xref, "UserUnit", "2")
        doc.save(folder / "user-unit.pdf")
    with fitz.open(source) as doc:
        doc.xref_set_key(doc[1].xref, "CropBox", "[-20 40 380 475]")
        doc.save(folder / "out-of-media-crop.pdf")
    with fitz.open(source) as doc:
        page = doc[0]
        page.insert_link({"kind": fitz.LINK_URI, "from": fitz.Rect(40, 100, 80, 112), "uri": "https://example.com"})
        doc.save(folder / "preview-external.pdf")
    reorder = folder / "reorder-source.pdf"
    with fitz.open() as doc:
        for i, label in enumerate(("ALPHA", "BRAVO", "CHARLIE")):
            page = doc.new_page(width=400 + i * 15, height=500 + i * 20)
            page.insert_text((50, 80), f"{label} searchable span", fontsize=12+i, color=(0.1*i, 0.2, 0.6))
            if i == 0:
                page.set_cropbox(fitz.Rect(8, 20, 370, 455))
                note = page.add_text_annot((120, 110), "Old note travels with ALPHA")
                doc.xref_set_key(note.xref, "P", f"{page.xref} 0 R")
                page.set_rotation(90)
            if i == 1:
                mark = page.add_highlight_annot(fitz.Rect(49, 65, 163, 81))
                mark.set_info(content="Old highlight travels with BRAVO")
                mark.update()
        doc.set_metadata({"title": "Three original pages", "author": "Synthetic QA"})
        doc.save(reorder)
    for suffix in ("outline", "link", "named", "labels", "other-annotation"):
        with fitz.open(reorder) as doc:
            if suffix == "outline": doc.set_toc([[1, "Original ALPHA", 1]])
            if suffix == "link": doc[1].insert_link({"kind": fitz.LINK_GOTO, "from": fitz.Rect(40, 90, 130, 115), "page": 0})
            if suffix == "named": doc.xref_set_key(doc.pdf_catalog(), "Dests", f"<< /Alpha [{doc[0].xref} 0 R /Fit] >>")
            if suffix == "labels": doc.set_page_labels([{"startpage": 0, "prefix": "Original-", "style": "D", "firstpagenum": 1}])
            if suffix == "other-annotation": doc[1].add_file_annot((59, 82), b"synthetic", "mock.txt")
            doc.save(folder / f"reorder-{suffix}.pdf")
elif sys.argv[1] == "check":
    with fitz.open(source) as old, fitz.open(out) as new:
        assert len(old) == len(new) == 2
        assert new.metadata["title"] == old.metadata["title"]
        for i in range(2):
            assert new[i].get_text() == old[i].get_text()
            assert not new[i].get_images()
            assert new[i].cropbox == old[i].cropbox
        p1, p2 = new[0], new[1]
        assert list(p1.annots() or []) == []
        notes = list(p2.annots() or [])
        assert len(notes) == 2 and all(note.type[1] == "Text" for note in notes)
        assert notes[0].info["content"] == "existing note"
        assert notes[1].info["content"] == "বাংলা note — test only"
        assert notes[1].rect.x0 > p2.rect.width / 2 and p2.rect.contains(notes[1].rect)
    print("Independent parse: intact searchable text, boxes, metadata and existing note; native Bengali sticky note on page 2.")
elif sys.argv[1] == "check-rotation":
    with fitz.open(folder / "rotation-source.pdf") as original:
        assert [p.rotation for p in original] == [90, 180], "Regression fixture must use a nonzero inherited rotation"
        for name, angle in (("clockwise.pdf", 270), ("counterclockwise.pdf", 90)):
            with fitz.open(folder / name) as copy:
                assert len(copy) == len(original) == 2
                assert copy.metadata["title"] == original.metadata["title"]
                assert [p.rotation for p in copy] == [90, angle]
                for i in range(2):
                    before, after = original[i], copy[i]
                    assert before.get_text() == after.get_text()
                    assert before.get_text("words") == after.get_text("words")
                    assert before.read_contents() == after.read_contents()
                    assert before.mediabox == after.mediabox and before.cropbox == after.cropbox
                    assert not after.get_images()
                    assert [a.info["content"] for a in before.annots() or []] == [a.info["content"] for a in after.annots() or []]
                old_pixmap, new_pixmap = original[0].get_pixmap(), copy[0].get_pixmap()
                assert (old_pixmap.width, old_pixmap.height) == (new_pixmap.width, new_pixmap.height)
                # PDFsharp reserializes the page-level transparency group. Allow negligible 1/255 rounding.
                assert max(abs(a - b) for a, b in zip(old_pixmap.samples, new_pixmap.samples)) <= 1
                assert copy[1].rect.width == original[1].rect.height and copy[1].rect.height == original[1].rect.width
    print("Independent rotation parse: selected inherited 180° rotates left or right; other page retains its rotation and decoded content stream; searchable text, boxes and note retained.")
elif sys.argv[1] == "check-highlight":
    with fitz.open(source) as original, fitz.open(folder / "highlighted.pdf") as edited:
        assert len(original) == len(edited) == 2
        assert original.metadata["title"] == edited.metadata["title"]
        for i in range(2):
            a, b = original[i], edited[i]
            assert a.read_contents() == b.read_contents()
            assert a.get_text("words") == b.get_text("words")
            assert a.cropbox == b.cropbox and a.mediabox == b.mediabox
            assert a.rotation == b.rotation and a.get_images() == b.get_images()
        page1, page2 = edited[0], edited[1]
        assert not list(page1.annots() or [])
        note, mark = list(page2.annots() or [])
        assert note.type[1] == "Text" and note.info["content"] == "existing note"
        assert mark.type[1] == "Highlight" and abs(mark.opacity - 0.36) < 0.001
        for actual, expected in zip(mark.vertices, ((18.5, 43.5), (277.5, 43.5), (18.5, 65.25), (277.5, 65.25)), strict=True):
            assert all(abs(v - q) < 0.05 for v, q in zip(actual, expected, strict=True)), mark.vertices
        # Appearance actually changes a white interior pixel, without touching an outside pixel.
        before, after = original[1].get_pixmap(), page2.get_pixmap()
        assert before.pixel(260, 60) == (255, 255, 255)
        assert after.pixel(260, 60)[2] < 235
        assert before.pixel(300, 87) == after.pixel(300, 87)
        # Independently edit then reopen the native annotation; no re-encoding the page.
        mark.set_info(content="editable native highlight")
        mark.update(opacity=.55)
        edited.save(folder / "independently-edited-highlight.pdf")
    with fitz.open(folder / "independently-edited-highlight.pdf") as reopened, fitz.open(source) as original:
        page = reopened[1]
        updated = [ann for ann in page.annots() if ann.type[1] == "Highlight"][0]
        assert updated.info["content"] == "editable native highlight"
        assert abs(updated.opacity - .55) < .001
        assert page.read_contents() == original[1].read_contents()
    print("Independent native Highlight: exact crop-relative quad, visible appearance, editable annotation and unchanged searchable page content.")
elif sys.argv[1] == "check-reorder":
    import shutil
    import subprocess
    old_path = folder / "reorder-source.pdf"
    for name, order in (("reordered.pdf", (1, 2, 0)), ("reordered-back.pdf", (2, 0, 1))):
        path = folder / name
        with fitz.open(old_path) as original, fitz.open(path) as copy:
            assert len(original) == len(copy) == 3
            for field in ("title", "author"):
                assert original.metadata[field] == copy.metadata[field]
            for index, old_index in enumerate(order):
                before, after = original[old_index], copy[index]
                assert before.read_contents() == after.read_contents()
                assert before.get_text("dict") == after.get_text("dict")
                assert not after.get_images()
                assert before.cropbox == after.cropbox and before.mediabox == after.mediabox
                assert before.rotation == after.rotation
                if old_index == 0:
                    note = list(after.annots())[0]
                    assert note.type[1] == "Text" and note.info["content"] == "Old note travels with ALPHA"
                    assert int(copy.xref_get_key(note.xref, "P")[1].split()[0]) == after.xref
                elif old_index == 1:
                    mark = list(after.annots())[0]
                    assert mark.type[1] == "Highlight" and mark.info["content"] == "Old highlight travels with BRAVO"
                    assert mark.vertices == list(before.annots())[0].vertices
                else:
                    assert not list(after.annots() or [])
        if shutil.which("pdftotext"):
            text = subprocess.check_output(["pdftotext", str(path), "-"], text=True)
            labels = [("ALPHA", "BRAVO", "CHARLIE")[i] for i in order]
            assert [p.split()[0] for p in text.split("\f") if p.strip()] == labels
    print("Independent reorder: both directions, decoded streams, searchable spans, page boxes/rotation and note ownership preserved.")
else:
    raise SystemExit("expected make, check, check-rotation, or check-highlight")
