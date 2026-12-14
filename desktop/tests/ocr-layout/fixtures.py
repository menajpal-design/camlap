"""Synthetic text-only fixture generator and independent python-docx edit/save check."""
import pathlib
import sys

folder = pathlib.Path(sys.argv[2])
folder.mkdir(parents=True, exist_ok=True)
if sys.argv[1] == "make":
    from PIL import Image, ImageDraw, ImageFont
    font = ImageFont.truetype("/usr/share/fonts/truetype/noto/NotoSansBengali-Regular.ttf", size=55)
    pages = [
        [("বাংলা 123 English", "বাংলা 456 English"), ("বাংলা 789 English", "বাংলা 101 English")],
        [("বাংলা 222 Second", "বাংলা 333 English"), ("বাংলা 444 English", "বাংলা 555 English")],
    ]
    # The Bengali font does not include Latin in all distributions; render Latin separately.
    latin = ImageFont.truetype("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", size=52)
    for i, paragraphs in enumerate(pages, 1):
        img = Image.new("RGB", (1050, 1250), "white")
        d = ImageDraw.Draw(img)
        for j, paragraph in enumerate(paragraphs):
            for k, line in enumerate(paragraph):
                y = 130 + j * 470 + k * 89
                bn, en = line.split(" ", 1)
                d.text((100, y), bn, font=font, fill="black")
                d.text((235, y + 5), en, font=latin, fill="black")
        img.save(folder / f"page{i}.png")
elif sys.argv[1] == "check":
    import zipfile
    from docx import Document
    source = folder / "result.docx"
    with zipfile.ZipFile(source) as z:
        assert not any(name.startswith("word/media/") for name in z.namelist())
    doc = Document(source)
    group = [[]]
    for p in doc.paragraphs:
        if p.paragraph_format.page_break_before:
            group.append([])
        group[-1].append(p.text)
    assert len(group) == 4 and len(group[0]) >= 2 and any("\n" in p for p in group[0]), group
    assert "বাংলা" in "\n".join(group[0]) and "English" in "\n".join(group[0])
    assert "Second" in "\n".join(group[1])
    assert group[2] == [""]
    assert group[3] == ["  বাংলা সংশোধন\tEnglish & manual\nline two", "next paragraph"]
    doc.paragraphs[-1].text = "Edited independently • বাংলা"
    target = folder / "edited.docx"
    doc.save(target)
    assert Document(target).paragraphs[-1].text == "Edited independently • বাংলা"
    print("Independent python-docx: four source-page groups, editable bilingual paragraphs and soft breaks, blank page, manual whitespace, no raster.")
else:
    raise SystemExit("expected make or check")
