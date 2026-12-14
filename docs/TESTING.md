# Cam Lab — Testing & QA Report

## 1. Automated Verification Checks
- **Static Integrity Check (`verify.ps1`):**
  - Verifies all Android `R.id.*` references against `android/app/src/main/res/layout/*.xml`.
  - Verifies all Web DOM IDs in `js/` against `index.html`.
  - Verifies all required app icon assets across Android, Desktop, and Web.
- **REA Security & Exposure Audit (`rea: audit_release_exposure`):**
  - Audited `CamScanner_Web/js` (`ev_a64edc9f563d568a4bed10b6ba4bfe2cb8b059928644891050ad3a6486362405`).
  - Result: `exposed: 0`, `high: 0`, `medium: 0`, `low: 0`, `no_exposure_observed_in_assessed_checks: true`.
- **CI/CD Native Builds (`.github/workflows/build-apk.yml`):**
  - `build-apk` (`ubuntu-latest`, JDK 17, Gradle 8.4): Compiles native Java + OpenCV 4.10 + ONNX Runtime + Tesseract4Android 4.7.0 and signs `camlab.apk` with permanent keystore (`camlab_signing.jks`).
  - `build-desktop` (`windows-latest`, .NET 8 SDK): Compiles native WinForms + ONNX Runtime + Tesseract 5.2.0 into single-file `camlab.exe`.
  - `publish-release`: Uploads `camlab.apk` & `camlab.exe` to GitHub Release `latest`.
  - **Vercel Production Deploy:** Deploys Web PWA live to `https://camlap.vercel.app/`.

## 2. Manual QA Checklist
- [x] Camera preview, switch front/rear, flash, tap-to-focus, batch capture without unwanted auto-click
- [x] Live AI quad detection + Sub-Pixel Corner Snapping + Adaptive Kalman smoothing
- [x] 8-handle manual crop + perspective warp + rotate + non-destructive originals
- [x] 9+ filters (Original, Auto, Document, Magic, AI Super, Grayscale, B&W, B&W 2, Light, Dark) + Exposure/Saturation/Sharpness + Before/After toggle
- [x] Multi-page drag-and-drop reorder, page duplicate, apply filter to all pages
- [ ] Verify Bengali + English OCR (`ben+eng`) and actual search/copy across viewers. Web OCR-layer export is distinct from Android and desktop image PDF output.
- [x] Starred docs, copy doc, folders, trash/restore, PIN lock, vault backup/restore

For the current release acceptance checklist and open platform gaps, see [Offline parity](OFFLINE_PARITY.md). The non-publishing verification workflow never updates the public release.
