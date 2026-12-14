# Android OCR and capture checks

Run `sh android/tests/host/test-auto-capture.sh` from the repository root with a JDK.
This tests outline validation, stable frame count and time, blank/moving frames, duplicate batch
capture prevention, and a paused camera stream. It is not a CameraX or OCR integration test.

Test on an Android device with the build-bundled `ben.traineddata` and `eng.traineddata`:

1. In Airplane Mode, open Tools → OCR and import a clean page with both বাংলা and English.
   Confirm both are extracted and remain intact when copied or exported to text.
2. Use the OCR screen's camera to scan the same page. Verify the image returns to the
   standalone OCR screen and yields editable text, not a batch handoff.
3. Default capture is manual. Turn on Auto in the document viewfinder or Settings.
   Hold one fully visible page still, then keep it in view: exactly one batch photo.
   Remove the page from view before presenting another: exactly one new photo.
4. Check that moving the paper, showing no visible page, opening the gallery, or sending the
   camera app to the background doesn't cause automatic capture. In non-document modes
   verify the manual shutter and tap-to-focus still work.

## Searchable scan PDF

Run `sh android/tests/host/test-searchable-scan-pdf.sh` with Java and Poppler
(`pdftotext`, `pdftoppm`). The script verifies exact Bengali and English words,
Bengali numerals, two-page order, rejection of invalid text bounds, and that
rendering the scan looks identical with or without the OCR layer. If installed,
pypdf and PyMuPDF provide an additional extraction and actual search check.

On an Android build with both language models, open a saved two-page bilingual
scan, then tap Share → **সার্চযোগ্য PDF (বাংলা + ইংরেজি)** in airplane mode.
Open the exported file in a separate reader. Verify that both languages can be
found and copied, in page order, and that the page image is unchanged.
Also verify a blank-only scan reports no recognized text and still supports
the ordinary image-only PDF export. A mixed export should keep any blank pages.

### Paper whitening

Run `sh android/tests/host/test-document-whitening.sh` with a JDK. It exercises
the production filter with generated paper under gradient and hard shadows,
checking that the paper is white while faint pencil strokes and colored stamps
remain visible. To save a before/after pair, pass two output PNG filenames.
The fixture is synthetic and does not replace a scan on a physical phone.
