#!/bin/sh
set -eu
here=$(CDPATH='' cd -- "$(dirname -- "$0")" && pwd)
android=$(CDPATH='' cd -- "$here/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT HUP INT TERM
src="$android/app/src/main/java/com/camlab/studio"
javac -encoding UTF-8 -d "$work" "$src/NativeOfficeWriter.java" "$here/StructuredScanDocxTest.java"
if [ -n "${TESSDATA_DIR:-}" ]; then
    TESSDATA_DIR=$(CDPATH='' cd -- "$TESSDATA_DIR" && pwd)
    cd "$work"
    python3 - "$work" <<'FIXTURES'
import pathlib, subprocess, sys
from PIL import Image, ImageDraw, ImageFont, features

assert features.check("raqm"), "Pillow needs RAQM to render the Bengali fixture."
work = pathlib.Path(sys.argv[1])
for name, family, script, text in (
    ("bengali", "Noto Sans Bengali", "bn", "বাংলা লেখা\nবাংলাদেশ"),
    ("english", "DejaVu Sans", "en", "English sample\nDocument scan"),
):
    path = subprocess.check_output(["fc-match", "-f", "%{file}", family], text=True)
    font = ImageFont.truetype(path, 86, layout_engine=ImageFont.Layout.RAQM)
    image = Image.new("L", (1200, 430), 255)
    ImageDraw.Draw(image).multiline_text((100, 80), text, fill=12, font=font, spacing=22, language=script)
    image.save(work / (name + ".tif"), dpi=(300, 300))
FIXTURES
    tesseract "$work/bengali.tif" "$work/ocr0" --tessdata-dir "$TESSDATA_DIR" -l ben+eng --psm 6
    tesseract "$work/english.tif" "$work/ocr1" --tessdata-dir "$TESSDATA_DIR" -l ben+eng --psm 6
    java -cp "$work" com.camlab.studio.StructuredScanDocxTest "$work/structure.docx" real
else
    java -cp "$work" com.camlab.studio.StructuredScanDocxTest "$work/structure.docx"
fi
python3 - "$work" <<'PY'
import sys, zipfile, pathlib, xml.etree.ElementTree as ET
ns = {"w": "http://schemas.openxmlformats.org/wordprocessingml/2006/main"}
work = pathlib.Path(sys.argv[1])
def load(name):
    with zipfile.ZipFile(work / name) as package:
        assert package.testzip() is None
        assert set(package.namelist()) == {"[Content_Types].xml", "_rels/.rels", "word/document.xml"}
        for entry in package.namelist():
            ET.fromstring(package.read(entry))
        return ET.fromstring(package.read("word/document.xml"))

def texts(paragraph):
    return [el.text for el in paragraph.findall(".//w:t", ns)]

root = load("structure.docx")
paragraphs = root.findall("w:body/w:p", ns)
assert [texts(p) for p in paragraphs] == [
    ["বাংলা লেখা", "English details & <notes>"], ["Second paragraph"], [], ["পৃষ্ঠা তিন"]]
assert [p.find("w:pPr/w:pageBreakBefore", ns) is not None for p in paragraphs] == [False, False, True, True]
assert len(root.findall(".//w:br", ns)) == 1
assert not root.findall(".//w:drawing", ns)
if (work / "actual.docx").exists():
    root = load("actual.docx")
    paras = root.findall("w:body/w:p", ns)
    assert any("বাংলাদেশ" in line for line in texts(paras[0])), texts(paras[0])
    assert "English sample" in texts(paras[1]), texts(paras[1])
    assert paras[1].find("w:pPr/w:pageBreakBefore", ns) is not None
    assert root.find("w:body/w:sectPr/w:pgSz", ns).attrib["{%s}w" % ns["w"]] == "12240"
try:
    from docx import Document
except ImportError:
    pass
else:
    doc = Document(work / "structure.docx")
    assert doc.paragraphs[0].text == "বাংলা লেখা\nEnglish details & <notes>"
    assert doc.paragraphs[2].paragraph_format.page_break_before is True
    doc.paragraphs[0].add_run(" সম্পাদিত")
    doc.save(work / "modified.docx")
    assert Document(work / "modified.docx").paragraphs[0].text.endswith(" সম্পাদিত")
print("Structured scan DOCX tests passed")
PY
