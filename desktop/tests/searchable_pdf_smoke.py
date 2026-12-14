"""Verify the native OCR/PDF backend on Linux (not the Windows GUI).
Requires Pillow+RAQM, Noto Bengali fonts, Tesseract, and Poppler.
Pass a tessdata directory containing ben.traineddata and eng.traineddata.
"""
import argparse
import base64
import re
import shutil
import subprocess
import tempfile
import unicodedata
from pathlib import Path
from xml.etree import ElementTree

from PIL import Image, ImageChops, ImageDraw, ImageFont


def verify(tessdata, fonts):
    source = Path(__file__).resolve().parents[1] / "SearchableScanPdf.cs"
    font = base64.b64decode(re.search(r'PdfFont = "([^"]+)"', source.read_text(encoding="utf-8"))[1])
    english = ImageFont.truetype(str(fonts / "NotoSans-Regular.ttf"), 96)
    bengali = ImageFont.truetype(str(fonts / "NotoSansBengali-Regular.ttf"), 104)
    cases = [(300, 600, "SCAN ONE", "বাংলা লেখা"), (1400, 2150, "SCAN TWO", "বাংলা বই")]

    with tempfile.TemporaryDirectory(prefix="camlab-pdf-smoke-") as tmp:
        work = Path(tmp)
        for asset in ("eng.traineddata", "ben.traineddata"):
            shutil.copyfile(tessdata / asset, work / asset)
        (work / "pdf.ttf").write_bytes(font)
        (work / "pdf-config").write_text("tessedit_create_pdf 1\n", encoding="ascii")
        for i, (x, y, en, bn) in enumerate(cases):
            # 300 dpi A4, with text at two different positions to catch coordinate shifts.
            page = Image.new("RGB", (2480, 3508), "white")
            draw = ImageDraw.Draw(page)
            draw.text((x, y), en, font=english, fill="black")
            draw.text((x, y + 170), bn, font=bengali, fill="black")
            page.save(work / f"source-{i}.jpg", dpi=(300, 300), quality=95)
        (work / "pages.txt").write_text("source-0.jpg\nsource-1.jpg\n", encoding="ascii")
        subprocess.run(
            ["tesseract", "pages.txt", "test", "--tessdata-dir", ".", "-l", "ben+eng",
             "--oem", "1", "--psm", "3", "--dpi", "300", "./pdf-config"],
            cwd=work, check=True,
        )
        subprocess.run(["pdftotext", "-bbox", "test.pdf", "words.html"], cwd=work, check=True)
        subprocess.run(["pdfimages", "-j", "test.pdf", "restored"], cwd=work, check=True)
        pages = ElementTree.parse(work / "words.html").findall(".//{*}page")
        assert len(pages) == len(cases), "Wrong number of PDF pages"
        for i, (page, (x, y, en, bn)) in enumerate(zip(pages, cases)):
            assert abs(float(page.get("width")) - 210 / 25.4 * 72) < 0.2, "Incorrect A4 width"
            assert abs(float(page.get("height")) - 297 / 25.4 * 72) < 0.2, "Incorrect A4 height"
            words = page.findall("{*}word")
            actual = [unicodedata.normalize("NFC", word.text) for word in words]
            assert actual == (en + " " + bn).split(), (i, actual)
            for j, word in enumerate(words):
                xx = float(word.get("xMin")) * 300 / 72
                yy = float(word.get("yMin")) * 300 / 72
                assert x - 12 < xx < x + 350 and abs(yy - (y + (170 if j >= 2 else 0))) < 20, (i, j, xx, yy)
            with Image.open(work / f"source-{i}.jpg") as original, Image.open(work / f"restored-{i:03d}.jpg") as rendered:
                assert not ImageChops.difference(original, rendered).getbbox(), "The PDF altered the source raster"
    print("PASS: both PDF pages preserve the scan and contain correctly positioned Bengali/English text.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("tessdata", type=Path)
    parser.add_argument("--fonts", type=Path, default=Path("/usr/share/fonts/truetype/noto"))
    options = parser.parse_args()
    verify(options.tessdata, options.fonts)
