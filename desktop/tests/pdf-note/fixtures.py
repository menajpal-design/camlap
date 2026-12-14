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
else:
    raise SystemExit("expected make or check")
