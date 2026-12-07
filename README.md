# Cam Lab (`camlab`) — Professional Cross-Platform Document Scanner

**Cam Lab (`camlab`)** is a production-ready, privacy-first, offline-capable document scanning, OCR, PDF productivity, and ID/Passport photo studio built across **Android (Native Java + OpenCV + ONNX)**, **Web (Responsive PWA)**, and **Windows Desktop (Native .NET 8 WinForms)**.

---

## Key Capabilities

- **Live Camera Scanner & 277 MB Quad-Brain Offline AI:** Automatic 4-corner document boundary detection (`FastViT-SA24` + `U2-Net` + `FastViT-T8` + `LCNet-050 Point`), sub-pixel Sobel corner snapping, adaptive Kalman smoothing, manual 8-handle corner editing with magnifier loupe, camera switch, flash/torch, resolution selector, and optional user-controlled auto-capture.
- **Non-Destructive Image Enhancement Studio:** Original, Auto Enhance, Document, Magic Color, Grayscale, Black & White, Light, Dark, AI Super Filter, Curved Page Dewarping, Handwriting Eraser, Watermark Remover, Photo Restorer, De-Moire, HD Restore, plus Brightness, Contrast, Exposure, Saturation, Sharpness, and Before/After comparison.
- **Multi-Page Document Editor:** Continuous batch scanning, multi-image import, drag-and-drop page reordering, page duplication, deletion, individual or batch filter application, rotation, and per-page crop.
- **Offline Bengali + English Neural OCR:** Powered by `Tesseract4Android 4.7.0` (Android), `Tesseract 5.2.0` (Desktop), and `Tesseract.js` (`ben+eng`, Web) with per-page OCR storage, full-text document search, TXT/Word/Excel export, and **Searchable PDF** export.
- **Full PDF Toolkit:** Image-to-PDF, multi-page PDF creation with metadata (Title/Author/Creator), preview, merge, split, page extraction, rotation, reordering, compression, password protection, long-image stitching, and direct printing.
- **Document Library & Vault:** Recent, All, Starred, Folders (create/rename/move), Tags, Copy/Duplicate document, Trash/Recycle Bin with restore, Sort by Name/Date/Size, Grid/List views, PIN Lock, local account profile, storage usage meter, and configurable Cloud Sync / encrypted vault backup.

---

## Platform Architecture

| Platform | Tech Stack | Entry Point / Build Output |
| :--- | :--- | :--- |
| **Web (PWA)** | Vanilla HTML5, CSS3, ES2022 JS, ONNX Runtime Web, Tesseract.js, jsPDF | [index.html](index.html) → Live: `https://camlap.vercel.app/` |
| **Android (Native)** | Java 17, AndroidX, CameraX, OpenCV 4.10, ONNX Runtime Android, Tesseract4Android 4.7.0, ML Kit | [android/app/build.gradle](android/app/build.gradle) → `camlab.apk` |
| **Windows Desktop (Native)** | C# / .NET 8 WinForms, ONNX Runtime, Tesseract 5.2.0, QRCoder, Single-File EXE | [desktop/CamLabDesktop.csproj](desktop/CamLabDesktop.csproj) → `camlab.exe` |

---

## Documentation

- [Architecture Report](docs/ARCHITECTURE.md)
- [Features Matrix](docs/FEATURES.md)
- [Master Upgrade Implementation Plan](docs/IMPLEMENTATION_PLAN.md)
- [REA Reference Investigation & Audit](docs/REA-INVESTIGATION.md)
- [Client & Sync API Reference](docs/API.md)
- [Testing & QA Checklist](docs/TESTING.md)

---

## Quick Start

- **Web:** Open `index.html` in a modern browser or run `RUN_WEBSITE.bat`.
- **Android / Desktop CI Builds:** Automatically built and published to GitHub Releases via [.github/workflows/build-apk.yml](.github/workflows/build-apk.yml).
