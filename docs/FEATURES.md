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
| **Searchable PDF & PDF Metadata** | ✅ (Invisible OCR text layer + jsPDF properties) | ✅ (Native Android PDF + Print) | ✅ (`SimplePdfWriter` + Print) |
| **PDF Tools (Merge, Split, Compress, Password, Long Image)** | ✅ | ✅ (`PdfToolsActivity`) | ✅ (`MainForm.Studios.cs`) |
| **Document Vault (Folders, Starred, Copy, Trash, PIN Lock, OCR Search)** | ✅ | ✅ (`DocumentStore.java`) | ✅ (`DocumentStore.cs`) |
| **Document Reader, ID Card 2-Side, Passport Studio, Watermark/Sign** | ✅ | ✅ | ✅ |
| **Vault Backup/Restore & Configurable Sync** | ✅ (`.camlab.json` export/import + Storage Meter) | ✅ (Local vault + Share) | ✅ (Local `%LocalAppData%\camlab` vault) |
