#!/bin/sh
set -eu
android="$(CDPATH='' cd -- "$(dirname -- "$0")/../.." && pwd)"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT HUP INT TERM
writer="$android/app/src/main/java/com/camlab/studio/SearchableScanPdf.java"
test_source="$android/tests/host/SearchableScanPdfTest.java"
if command -v javac >/dev/null 2>&1; then
    javac -encoding UTF-8 -d "$tmp" "$writer" "$test_source"
else
    cat > "$tmp/Compile.java" <<'JAVASOURCE'
import javax.tools.ToolProvider;
class Compile {
    public static void main(String[] args) {
        System.exit(ToolProvider.getSystemJavaCompiler().run(null, System.out, System.err, args));
    }
}
JAVASOURCE
    java "$tmp/Compile.java" -encoding UTF-8 -d "$tmp" "$writer" "$test_source"
fi
java -cp "$tmp" com.camlab.studio.SearchableScanPdfTest "$tmp/search.pdf" "$tmp/plain.pdf"
pdftotext -f 1 -l 1 "$tmp/search.pdf" "$tmp/first.txt"
pdftotext -f 2 -l 2 "$tmp/search.pdf" "$tmp/second.txt"
grep -Fq 'বাংলা পরীক্ষা English invoice' "$tmp/first.txt"
grep -Fq 'মূল্য ১,২৫০ টাকা' "$tmp/first.txt"
grep -Fq 'দ্বিতীয় পৃষ্ঠা — Scan 2' "$tmp/second.txt"
! grep -Fq 'INVALID BOUNDS' "$tmp/first.txt"
pdftoppm -f 1 -l 1 -r 40 -singlefile "$tmp/search.pdf" "$tmp/search"
pdftoppm -f 1 -l 1 -r 40 -singlefile "$tmp/plain.pdf" "$tmp/plain"
cmp "$tmp/search.ppm" "$tmp/plain.ppm"
if command -v python3 >/dev/null 2>&1 && python3 -c "import pypdf" 2>/dev/null; then
    python3 - "$tmp/search.pdf" <<'PY'
import sys
from pypdf import PdfReader
pdf = PdfReader(sys.argv[1])
assert len(pdf.pages) == 2
assert "বাংলা পরীক্ষা English invoice" in pdf.pages[0].extract_text()
assert "মূল্য ১,২৫০ টাকা" in pdf.pages[0].extract_text()
assert "দ্বিতীয় পৃষ্ঠা — Scan 2" in pdf.pages[1].extract_text()
PY
fi
if command -v python3 >/dev/null 2>&1 && python3 -c "import fitz" 2>/dev/null; then
    python3 - "$tmp/search.pdf" <<'PYTEST'
import sys
import fitz
with fitz.open(sys.argv[1]) as pdf:
    for index, term in ((0, "বাংলা পরীক্ষা"), (0, "English invoice"), (1, "দ্বিতীয় পৃষ্ঠা")):
        hits = pdf[index].search_for(term)
        assert hits, (term, pdf[index].get_text())
        assert all(0 <= hit.x0 < hit.x1 < 595 and 0 <= hit.y0 < hit.y1 < 842 for hit in hits)
PYTEST
fi
printf '%s\n' 'Android PDF writer: Bengali & English extracted on separate pages; visible scans unchanged.'
