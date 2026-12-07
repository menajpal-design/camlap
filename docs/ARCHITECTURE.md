# Cam Lab — Project Architecture Report

> **Audit Baseline:** Git tag `pre-master-upgrade-v6.85.0` (commit `09c1137`)  
> **Repository Root:** `CamScanner_Web/`  
> **Brand Identity:** Strictly **Cam Lab (`camlab`)** (`#00A884` teal primary, light/dark themes, Bengali + English UI).

---

## 1. Existing Multi-Platform Stack

Cam Lab is a three-platform native/web monorepo with **zero server lock-in** (privacy-first local-first storage) and optional configurable cloud sync:

### A. Web Application (Responsive PWA)
- **Framework:** Vanilla HTML5 + CSS3 + modular ES2022 JavaScript (no heavy bundler required; deploys directly to Vercel at `https://camlap.vercel.app/`).
- **Core Modules (`js/`):**
  - `app.js` (273 KB): Main UI controller, routing across screens (Home, Files, Tools, Me, Doc Detail, Camera, Crop, Filter, ID Card, Passport, Watermark, OCR, PDF Tools, Document Reader).
  - `camlab_engine.js` (31.6 KB): Document vault state, folders, tags, trash, PIN lock, starred docs, OCR text index, local persistence (`localStorage` + IndexedDB fallback), storage telemetry, and configurable cloud sync adapter.
  - `ai_doc_detector.js` (20.7 KB): Client-side ONNX Runtime Web quad detector (`FastViT-T8` + `LCNet-050 Point` + optional `FastViT-SA24` / `U2-Net`) with sub-pixel edge snapping.
  - `image_processor.js` (92.2 KB): Perspective warp, 4-corner classical fallback, 9+ document filters, AI Super Filter, Curved Page Dewarping, Handwriting Eraser, Watermark Remover, Photo Restorer, De-Moire, HD Sharpen, and custom sliders.
  - `crop_view.js`: Interactive 8-handle perspective crop overlay with live magnifier loupe.
  - `ocr_engine.js`: `Tesseract.js` (`ben+eng`) worker wrapper with progress reporting and offline fallback.
  - `pdf_exporter.js`: `jsPDF` multi-page PDF builder, Searchable PDF text-layer generator, metadata writer, Word/Excel/PPT/Long-Image exporters, and print helper.
  - `passport_studio.js`, `idcard_scanner.js`, `watermark_signature.js`, `qr_real.js`, `suits.js`, `document_scanner.js`.

### B. Android Application (100% Native, Zero WebView)
- **Language / Build:** Java 17, Gradle 8.4, AGP 8, `compileSdk 34`, `minSdk 24`, ABIs `arm64-v8a` & `armeabi-v7a`.
- **Key Dependencies:** `androidx.appcompat`, `material`, `CameraX 1.3.4`, `org.opencv:opencv:4.10.0`, `onnxruntime-android:1.19.2`, `cz.adaptech.tesseract4android:tesseract4android:4.7.0`, ML Kit (Face, Selfie Segmentation, Latin Text, Barcode), ZXing.
- **Core Classes (`android/app/src/main/java/com/camlab/studio/`):**
  - `MainActivity.java`, `InAppCameraActivity.java`, `DocScannerActivity.java`, `DocumentReaderActivity.java`, `DocumentStore.java`, `AiDocumentDetector.java`, `NativeImageUtils.java`, `BengaliOcrEngine.java`, `NativePdfUtils.java`, `PdfToolsActivity.java`, `OcrActivity.java`, `IdCardActivity.java`, `PassportStudioActivity.java`, `WatermarkActivity.java`, `ReceiptTrackerActivity.java`, `CountObjectsActivity.java`, `CornerCropView.java`, `LiveQuadOverlayView.java`.
- **Bundled Offline AI:** 277.2 MB Quad-Brain ONNX (`FastViT-SA24` + `U2-Net` + `FastViT-T8` + `LCNet-050 Point`) + `ben.traineddata` & `eng.traineddata`.

### C. Windows Desktop Application (100% Native Single-File EXE)
- **Framework / Build:** C# / .NET 8.0 (`net8.0-windows`, WinForms, `PublishSingleFile=true`, `IncludeNativeLibrariesForSelfExtract=true`).
- **Key Dependencies:** `Microsoft.ML.OnnxRuntime 1.19.2`, `Tesseract 5.2.0`, `QRCoder 1.6.0`.
- **Core Files (`desktop/`):** `Program.cs`, `MainForm.cs`, `MainForm.Studios.cs`, `NativeEngine.cs`, `AiDocDetector.cs`, `CropPanel.cs`, `DocumentStore.cs`, `SimplePdfWriter.cs`, `ToolsDialogs.cs`.

---

## 2. Persistence, Storage & Security Model
- **Web:** Local browser storage (`camlab_docs_v1`, `camlab_folders_v1`, `camlab_profile_v1`, `camlab_sync_cfg_v1`) with strict filename sanitization, upload MIME/size validation (`<= 25 MB`), optional PIN lock, and user-configured Cloud Sync endpoint (zero hardcoded secrets).
- **Android:** App-private internal storage (`filesDir/camlab_vault/`, `SharedPreferences`) with `FileProvider` for safe sharing.
- **Desktop:** Per-user `%LocalAppData%\camlab\` vault (`documents.json`, page bitmaps, extracted ONNX models & Tesseract `tessdata`).

---

## 3. Build & CI Pipeline
- **CI Workflow:** `.github/workflows/build-apk.yml`
  - `build-apk` (`ubuntu-latest`): Downloads 277 MB ONNX + `tessdata_fast` (`ben` + `eng`), normalizes permanent PKCS12 keystore (`camlab_debug.p12` → `camlab_signing.jks`), runs `gradle -p android assembleDebug --no-daemon`.
  - `build-desktop` (`windows-latest`): Downloads 277 MB ONNX + `tessdata_fast`, runs `dotnet publish desktop/CamLabDesktop.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true`.
  - `publish-release`: Publishes `camlab.apk` and `camlab.exe` to GitHub Release tag `latest`.
  - **Web:** Automatically deployed to Vercel (`https://camlap.vercel.app/`).
