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
