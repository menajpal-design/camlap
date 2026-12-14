# Ruled table OCR → editable Excel

Windows Tools → **রেখাযুক্ত টেবিল → XLSX** or OCR Studio → **টেবিল XLSX**.
Supply an upright cropped JPG/PNG of one printed table with straight, visible
outer and inner rules, at least 2×2 and no merged cells. Geometry decides the
cell coordinates; OCR is run inside each proved cell separately with bundled
ben+eng Tesseract. The review grid is editable before writing a new file, and
clearly empty cells remain empty. Malformed or ambiguous grids, weak nonblank
recognition and wholly blank output are errors, not guesses. The existing
text-only OCR → Excel/CSV fallback remains separate. The source is never
changed. XLSX text is literal shared strings, even =SUM(...) or leading
zeros, and the save never overwrites an existing file.

The production tool bounds the OCR raster to 2000 px on its long edge, 24
rows, 16 columns and 240 cells. Preflight bounds the selected image to 32 MiB,
24 MP and 12,000 px along either side before Windows decodes it. This slice
does not handle skewed/perspective-warped, borderless, multi-table or merged
layouts. It does not infer column types, reproduce styling, read PDFs in this
mode, or guarantee accuracy on faint, handwriting-heavy or damaged input.
Always review recognized text.

From the repo root on .NET 8:

    dotnet run --project desktop/tests/table-ocr/TableOcrSmoke.csproj

The test proves exact 3×3 cell bounds, physical blank detection, rejects
borderless/merged/occluded/slanted/extra-divider shapes, parses an actual XLSX
package independently, and checks no-overwrite + invalid/empty refusal. To also
recognize the synthetic bilingual ruled fixture, pass a local directory with
both Tesseract Fast 4.1.0 language packs (the QA workflow already fetches
these into models/tessdata for Windows packaging):

    dotnet run --project desktop/tests/table-ocr/TableOcrSmoke.csproj -- --tessdata models/tessdata

On Windows the extended test exercises the production GDI + managed Tesseract
path. On Linux it runs the local Tesseract CLI on the exact derived cell
rectangles and verifies the recognized multilingual matrix in XLSX; that is
not a Windows runtime check. To keep the generated smoke workbooks for an
independent Excel/openpyxl read-back, also pass --out <empty-directory>.

To cross-compile (not run) the native test on Linux:

    dotnet build desktop/tests/table-ocr/TableOcrSmoke.csproj -p:TableNativeTests=true -p:EnableWindowsTargeting=true
