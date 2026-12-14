# Cam Lab (`camlab`) — Features Matrix

| Feature Area | Web (PWA) | Android (`camlab.apk`) | Desktop (`camlab.exe`) |
| :--- | :---: | :---: | :---: |
| **Live Camera Preview & Capture** | ✅ (`getUserMedia`, front/rear switch, batch) | ✅ (Native CameraX, tap-to-focus, flash, batch) | ✅ (File/Folder import & batch studio) |
| **Quad-Brain Offline AI Detection (277 MB)** | ✅ (ONNX Runtime Web + Sub-Pixel Snap) | ✅ (FastViT-SA24 + U2-Net + T8 + PointAI + Sub-Pixel Snap) | ✅ (FastViT-SA24 + U2-Net + T8 + PointAI + Sub-Pixel Snap) |
| **Adaptive Kalman Quad Smoothing** | ✅ | ✅ | N/A (static import) |
| **8-Handle Perspective Crop + Loupe** | ✅ | ✅ (`CornerCropView`) | ✅ (`CropPanel`) |
| **9+ Document Filters + Custom Sliders** | ✅ (Original, Auto, Document, Magic, AI Super, Gray, B&W, B&W2, Light, Dark + Bright/Contrast/Exposure/Sat/Sharp + Before/After) | ✅ (7 filters + AI Super Filter + Curved Dewarp + HD/DeMoire/EraseHW/Watermark/PhotoRestore) | ✅ (7 filters + AI Super Filter + Curved Dewarp + HD/DeMoire/EraseHW/Watermark/PhotoRestore) |
| **Multi-Page Editor (Reorder, Duplicate, Batch Filter)** | ✅ (Drag & Drop + Duplicate + Apply-All) | ✅ (Grid reorder, add/delete/rotate/crop) | ✅ (Duplicate Page + Apply-Filter-to-All + reorder) |
| **Offline Bengali + English Neural OCR** | ✅ (`Tesseract.js ben+eng` + per-page index) | ✅ (`Tesseract4Android 4.7.0` + bundled `ben`/`eng` + ML Kit) | ✅ (`Tesseract 5.2.0` + embedded `ben`/`eng` + WinRT fallback) |
| **Searchable PDF & PDF Metadata** | OCR layer; verify across PDF viewers | Image PDF and print; no OCR layer on normal scan export | Image PDF and print; searchable PDF not implemented |
| **PDF tools** | Multiple local operations; verify source preservation | Multiple operations; bitmap imports may lose source text; password parity unverified | Multiple local operations; verify password support and source preservation |
| **Document Vault (Folders, Starred, Copy, Trash, PIN Lock, OCR Search)** | ✅ | ✅ (`DocumentStore.java`) | ✅ (`DocumentStore.cs`) |
| **Document Reader, ID Card 2-Side, Passport Studio, Watermark/Sign** | ✅ | ✅ | ✅ |
| **Local backup and storage** | Local `.camlab.json` export/import | Local vault and file sharing | Local `%LocalAppData%\camlab` vault |

For a more precise platform-by-platform parity and release checklist, see [Offline parity](OFFLINE_PARITY.md).
