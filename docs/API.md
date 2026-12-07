# Cam Lab — Client Engine & Sync API Reference

Cam Lab operates **100% client-side / local-first** with zero mandatory cloud backend and zero hardcoded API keys.

## 1. Web Core Engine (`js/camlab_engine.js`)
- `csEngine.saveActivePageToLibrary(title)` — Saves processed + non-destructive `originalPages` into vault.
- `csEngine.reorderPageInCurrentDocument(fromIndex, toIndex)` — Drag-and-drop page reordering (syncs `pages`, `originalPages`, and `pageOcr`).
- `csEngine.duplicatePageInCurrentDocument(pageIndex)` — Duplicates a page in-place.
- `csEngine.toggleStarDocument(docId)` — Toggles `doc.starred` and pins starred items in library.
- `csEngine.duplicateDocument(docId)` — Clones a full multi-page document.
- `csEngine.renameFolder(folderId, newName)` — Renames a folder and updates assigned documents.
- `csEngine.savePageOcrText(docId, pageIndex, text)` — Associates OCR text with its source page and updates full-text `doc.ocrText`.
- `csEngine.getStorageStats()` — Returns `{ usedBytes, quotaBytes, usedPct, docCount, trashCount, folderCount }`.
- `csEngine.exportVaultBackupJson()` / `csEngine.importVaultBackupJson(jsonText)` — Full vault backup & restore.
- `CamLabEngine.sanitizeFilename(name)` / `CamLabEngine.validateUploadFile(file, maxMb)` — Security validation for uploads and exports.

## 2. Image & PDF Processing APIs
- `ImageProcessor.applyFilter(imageData, filterType, { brightness, contrast, exposure, saturation, sharpness })`
- `ImageProcessor.refineQuadSubPixel(sourceEl, quad4)`
- `ImageProcessor.dewarpCurvedCanvas(canvas)`
- `ImageProcessor.aiSuperFilter(canvas)`
- `PDFExporter.exportPagesToPDF(canvasList, filename, pageSize, { addPageNumbers, watermarkNote, password, ocrPages, metadata })`

## 3. Optional Self-Hosted Cloud Sync Contract
If you connect a personal backend (e.g., Supabase, Cloudflare R2, or custom REST server), configure your endpoint in local storage without committing credentials:
- `PUT /api/v1/vault` (Authorization: `Bearer <user-token>`) — Uploads `exportVaultBackupJson()` payload.
- `GET /api/v1/vault` (Authorization: `Bearer <user-token>`) — Retrieves user's private vault JSON for `importVaultBackupJson()`.
- **Environment Variables:** None required for local/offline operation. Never commit API keys or secrets into frontend JS.
