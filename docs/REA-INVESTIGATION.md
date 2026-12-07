# REA (Reverse Engineer Anything) Investigation & Reference Findings

This document records factual observations gathered using the connected **REA MCP Server** (`rea`, 274 tools) alongside public document-scanning workflow analysis. No private backend systems, proprietary source code, trademarks, or paid assets were copied.

---

## 1. Live REA Audit of Existing Cam Lab Project

### A. Repository Inventory (`inspect_artifact`)
- **Target:** `CamScanner_Web`
- **Root SHA-256 (`rea-directory-tree` v1):** `fd3aa32df15d7e332121194589d4fdfd7a35547ca77738ad84cad36f57cfa722`
- **Evidence ID:** `ev_5b9ad14c73835456453e96359aa842507247018f6e03c634098fbf6361efbc76`
- **Counts:** `2,254` nodes, `2,379` occurrences (`1,789` files, `590` directories), `0` integrity contradictions.

### B. Web JS Bundle Static Graph (`inspect_artifact` + `analyze_javascript_application`)
- **Target:** `CamScanner_Web/js`
- **Root SHA-256:** `460702a2b62daeaee30fbf41dac6aae67b667cd98e2fd6406a03203a4992126f`
- **Evidence IDs:** `ev_bd90542ab8a539e6f89ec15f6ebaa5ffe4a47c05d8ebf4d6bb435a8b7c784dfe` (inventory), `ev_80f1a6e74d4c2bb44d6ae2a85acb6d60c835334bdd6e719d7d37bae9e606dac2` (AST/semantic analysis).
- **Verified JS Inventory:** 13 verified JavaScript modules (largest: `app.js` 273 KB, `image_processor.js` 92 KB, `passport_studio.js` 41 KB, `camlab_engine.js` 31.6 KB, `pdf_exporter.js` 26.9 KB, `ai_doc_detector.js` 20.7 KB).
- **Static AST Metrics (`ocr_engine.js`, `ai_doc_detector.js`):** 3,821 AST nodes visited, 0 parse failures, 2,033 data-flow relations, 149 object-flow relations, 38 call-flow relations, 38 promise-ownership relations, 7 network request relations (ONNX model loading), 0 Electron IPC / BrowserWindow hooks.

---

## 2. Reference Document-Scanning Workflow Study (Clean-Room Spec)

Based on publicly documented professional mobile/desktop document scanner workflows:

1. **Camera-First Capture Loop:** Full-screen live preview → real-time 4-corner boundary overlay with velocity-adaptive smoothing → tap-to-focus + flash + camera switch + resolution selector → user-controlled auto-capture (or manual shutter at all times) → non-blocking batch capture queue.
2. **Perspective & Crop Pipeline:** 4-corner + 4-midpoint (8-handle) interactive editor with zoomed magnifier loupe → homography perspective warp → non-destructive retention of original uncropped/raw frames.
3. **Enhancement & Filter Pipeline:** Dedicated document modes (`Original`, `Auto Enhance`, `Document`, `Magic Color`, `Grayscale`, `Black & White`, `Light`, `Dark`, `AI Super Filter`) + fine-grained `Brightness`, `Contrast`, `Exposure`, `Saturation`, `Sharpness` + Before/After hold-to-compare.
4. **Multi-Page Session Management:** Thumbnail strip/grid with drag-and-drop reordering, page duplication, deletion, rotation, per-page crop, and "Apply Filter to All Pages".
5. **OCR & Searchability:** Background/worker OCR (`ben+eng`) preserving line breaks & reading order → editable text pane → per-page OCR storage indexed into global document search → TXT, Word, Excel, and Searchable PDF (invisible selectable text layer).
6. **PDF & Document Vault:** Merge, split, compress, password-protect, metadata (Title/Author/Creator), print, folders (create/rename/move), starred documents, copy document, trash with restore, sort by name/date/size, and configurable cloud sync/backup.
