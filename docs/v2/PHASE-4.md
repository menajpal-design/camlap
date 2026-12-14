# Phase 4 — structured OCR and editable Office files, first slice

The documented workflows run OCR locally; recognition is not a source of
verified identity information. Original scans and the user's existing OCR
edits remain separate. This slice does not implement arbitrary page layouts,
learned restoration or counting, or production AI translation.

## Android Word export

The scan editor has a separate all-page Word action using the local Bengali
and English Tesseract models. Recognized paragraphs and line breaks are
editable, and each source-page boundary maps to an explicit Word page break.
Pages without recognized text are kept blank and counted, and an all-blank
input does not produce a successful export. The existing current-page OCR
flow remains available. The 1–50 page range is explicit. This is a reflowed
text document, not a reconstruction of columns, images, tables or exact
typography. Host tests render genuine Bangla and English fixtures using
Tesseract, independently parse the OOXML and open/edit/save it with
python-docx; the packaged native Android iterator is compile-checked but
still requires handset runtime coverage.

## Web Word export

The offline OCR path uses actual Tesseract hOCR paragraph and line structure
where available. It creates editable Word paragraphs with hard line breaks
and explicit breaks between source scan pages. Existing edited OCR is not
re-recognized silently; the previous fallback and Excel literal text behavior
remain. The cold-offline Chromium test uses real bilingual content and parses
Word XML independently. Layout reading order and page breaks are preserved;
arbitrary columns, table topology, exact formatting and arbitrary fonts are not
claimed.

## Windows ruled tables to Excel

The standalone table path is intended for clear, axis-aligned printed grids.
It uses detected lines to identify cell bounds, runs the local Bengali and
English OCR on eligible cells, and presents an editable review before writing.
The resulting XLSX holds literal shared-string cells, not formulas or a
screenshot. Unrecognized/borderless/merged/skewed or otherwise unsupported
tables are not reconstructed by guessing. The earlier plain-text spreadsheet
export remains separate. See the native and host verification for the tested
grid class and remaining hardware/fixture limitations.

## Remaining

Advanced reading-order and layout reconstruction, mixed/merged/borderless
tables, genuine translation, learned restoration and object detection/counting,
heterogeneous scans and hardware acceptance. The [translation evaluation](TRANSLATION-EVALUATION.md)
is a shortlist and release-gate plan, not proof of a working language pack.

## Follow-up: Web Excel and Windows editable Word

Web now offers a separate offline ruled-table OCR action. It verifies complete visible row and column rules for one upright, tightly cropped table; ambiguous, borderless, visibly skewed and partially merged inputs are rejected. A universal grid parser is not claimed. Recognized Bengali/English values and intentional blanks are presented for review before export. XLSX cells are genuine editable strings with inert formula-like text. A cold-offline browser test drives actual upload and review and verifies the download with independent OpenPyXL.

Windows now supports editable DOCX from a selected contiguous range in current editor order. It uses real Bengali/English Tesseract TSV grouping, preserves recognized paragraphs, line breaks and source-page breaks, and provides a per-page text review. It never overwrites the source or invents text for a blank page. Existing OCR Studio's edited text can still be exported without rerunning OCR. See [Windows DOCX test and constraints](../../desktop/tests/ocr-layout/README.md). Exact visual layout, typography, photos and multicolumn reading order are outside this slice.

Android batch-image import now shares the same complete set of eight EXIF transforms as the HD path, including reflected and transposed scans. It scales the bounded decode before rotation/mirroring and reads the input without changing it. Host policy tests cover all eight orientations and bounded geometry; actual handset frame-rate and camera behavior are not claimed.
