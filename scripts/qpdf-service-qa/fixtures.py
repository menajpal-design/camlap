"""Generate trusted synthetic resources and independently inspect native diagnostics."""
import argparse
from hashlib import sha256
from io import BytesIO
from pathlib import Path
import re
import subprocess
import tempfile
import warnings

import fitz
import pikepdf
import pypdf

BLOCKED = ("encrypted", "encrypted-empty", "perm", "sig", "form", "widget", "javascript", "malformed")


def generate(directory):
    directory.mkdir(parents=True, exist_ok=True)
    with fitz.open() as src:
        for i in range(3):
            page = src.new_page(width=300, height=500)
            page.insert_text((32, 53), f"Searchable QA page {i+1} / DEMO-{i+1}")
        src[1].add_text_annot((70, 100), "Existing QA text note")
        base = src.tobytes(no_new_id=True)
    with pikepdf.Pdf.open(BytesIO(base)) as pdf:
        pdf.Root.Pages.Rotate = 90
        for i in (0, 1):
            if "/Rotate" in pdf.pages[i].obj:
                del pdf.pages[i].obj["/Rotate"]
        pdf.pages[2].obj.Rotate = 180
        plain = BytesIO()
        pdf.save(plain, deterministic_id=True)
        (directory / "plain.pdf").write_bytes(plain.getvalue())
    source = plain.getvalue()
    for name in BLOCKED:
        if name == "malformed":
            data, fixes = re.subn(rb"startxref\s+\d+", b"startxref\n1", source)
            assert fixes == 1
            (directory / "malformed.pdf").write_bytes(data)
        elif name.startswith("encrypted"):
            # Deterministic synthetic RC4 fixtures only; never used to encrypt real user data.
            writer = pypdf.PdfWriter(clone_from=BytesIO(source))
            writer.encrypt("" if name.endswith("empty") else "synthetic-password",
                           owner_password="synthetic-owner", algorithm="RC4-40")
            with (directory / f"{name}.pdf").open("wb") as output:
                writer.write(output)
        else:
            with pikepdf.Pdf.open(BytesIO(source)) as pdf:
                if name == "perm":
                    pdf.Root.Perms = pikepdf.Dictionary()
                if name == "sig":
                    pdf.pages[0].obj.QaOnly = pikepdf.Dictionary(Nested=pikepdf.Array([
                        pikepdf.Dictionary(Type=pikepdf.Name("/Sig"))]))
                if name == "form":
                    pdf.Root.AcroForm = pikepdf.Dictionary()
                if name == "widget":
                    pdf.pages[0].obj.Annots = pikepdf.Array([
                        pikepdf.Dictionary(Subtype=pikepdf.Name("/Widget"))])
                if name == "javascript":
                    pdf.Root.CamLabQa = pikepdf.Dictionary(S=pikepdf.Name("/JavaScript"), JS="synthetic QA marker")
                with warnings.catch_warnings():
                    warnings.simplefilter("ignore", pikepdf.PageCopyWarning)
                    pdf.save(directory / f"{name}.pdf", deterministic_id=True)


def independent(fixtures, outputs):
    original = fixtures / "plain.pdf"
    with fitz.open(original) as src:
        assert [page.rotation for page in src] == [90, 90, 180]
        source = pypdf.PdfReader(original)
        for tag, rotations in (("cw", [90, 180, 180]), ("ccw", [90, 0, 180])):
            path = outputs / f"{tag}.output.pdf"
            with fitz.open(path) as result:
                assert [page.rotation for page in result] == rotations
                assert [page.get_text() for page in result] == [page.get_text() for page in src]
                assert result[1].first_annot.info["content"] == "Existing QA text note"
            parsed = pypdf.PdfReader(path)
            assert [tuple(page.mediabox) for page in parsed.pages] == [tuple(page.mediabox) for page in source.pages]
            assert [page.get_contents().get_data() for page in parsed.pages] == [
                page.get_contents().get_data() for page in source.pages]
    for name in ("plain", *BLOCKED):
        original = fixtures / f"{name}.pdf"
        retained = outputs / f"{name}.input.pdf"
        assert sha256(retained.read_bytes()).digest() == sha256(original.read_bytes()).digest(), name
        if name != "plain":
            assert (outputs / f"{name}.output.pdf").stat().st_size == 0, name
    print("Independent PDF checks: preserved text, decoded streams, MediaBoxes, note, unaffected rotations, exact inputs")


def run_host(executable):
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        cases, outputs = root / "fixtures", root / "outputs"
        generate(cases)
        outputs.mkdir()
        for name in ("plain", *BLOCKED):
            (outputs / f"{name}.input.pdf").write_bytes((cases / f"{name}.pdf").read_bytes())
        for name, tag, angle, success in (
                ("plain", "cw", 90, True), ("plain", "ccw", -90, True),
                *((bad, bad, 90, False) for bad in BLOCKED)):
            src = outputs / f"{name}.input.pdf"
            dst = outputs / f"{tag}.output.pdf"
            assert subprocess.run([str(executable), str(src), str(dst), "1", str(angle)],
                                  timeout=8, check=False).returncode == (0 if success else 1), tag
        for mode in ("alias", "rw-input"):
            denied = outputs / f"{mode}.diagnostic.pdf"
            assert subprocess.run([str(executable), str(outputs / "plain.input.pdf"), str(denied), "1", mode],
                                  timeout=8, check=False).returncode == 1, mode
            assert not denied.exists() if mode == "alias" else denied.stat().st_size == 0
        independent(cases, outputs)
        print("Actual pinned qpdf C++ core passed both rotations, 8 document and 2 descriptor refusals on host")


def main():
    parser = argparse.ArgumentParser()
    modes = parser.add_mutually_exclusive_group(required=True)
    modes.add_argument("--generate", type=Path)
    modes.add_argument("--verify", type=Path, nargs=2, metavar=("FIXTURES", "OUTPUTS"))
    modes.add_argument("--host", type=Path)
    args = parser.parse_args()
    if args.generate:
        generate(args.generate)
    elif args.verify:
        independent(*args.verify)
    else:
        run_host(args.host.resolve())


if __name__ == "__main__":
    main()
