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
else:
    raise SystemExit("expected make, check, or check-rotation")
