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
