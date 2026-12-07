# Cam Lab — Master Upgrade Implementation Plan

All upgrades preserve existing working functionality across Android, Web, and Desktop while closing every remaining gap against the Professional Document Scanner specification.

| Phase | Scope | Target Files | Status |
| :--- | :--- | :--- | :--- |
| **Phase 1** | Full project audit, Git checkpoint (`pre-master-upgrade-v6.85.0`), REA audit, clean branding docs | `README.md`, `docs/*.md` | Completed |
| **Phase 2–4** | Camera resolution selector, user-controlled auto-capture toggle, full 9-filter suite (`Auto Enhance`, `Document`, `Light`, `Dark`, etc.), Exposure & Saturation sliders, Before/After comparison, non-destructive originals | `js/image_processor.js`, `js/app.js`, `index.html` | In Progress |
| **Phase 5** | Multi-page editor upgrades: Drag-and-drop page reordering, Duplicate page, Apply filter to all pages | `js/app.js`, `js/camlab_engine.js`, `desktop/MainForm.cs` | Pending |
| **Phase 6** | Per-page OCR persistence (`doc.pageOcr` + `doc.ocrText`), OCR full-text document search, Searchable PDF export (invisible text layer) | `js/ocr_engine.js`, `js/pdf_exporter.js`, `js/camlab_engine.js`, `js/app.js` | Pending |
| **Phase 7–8** | PDF metadata (Title/Author/Creator), Starred documents, Copy document, Rename folder, Sort by Size | `js/camlab_engine.js`, `js/pdf_exporter.js`, `js/app.js`, `index.html` | Pending |
| **Phase 9–12** | Local user account profile (register/login/logout with Web Crypto SHA-256), real storage usage meter, configurable Cloud Sync endpoint + 1-click Vault Backup/Restore, upload validation & filename sanitization, Desktop & Mobile parity | `js/camlab_engine.js`, `js/app.js`, `index.html`, `desktop/MainForm.cs` | Pending |
| **Phase 13–14** | REA release exposure audit, `verify.ps1` integrity check, GitHub Actions CI build (`camlab.apk` + `camlab.exe`), Vercel Web verification | `.github/workflows/build-apk.yml`, `docs/TESTING.md` | Pending |
