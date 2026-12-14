# Cam Lab offline parity and acceptance checklist

Target: equivalent local workflows with Cam Lab branding, not a copy of the
reference app's code or assets. Hosted accounts, sync/backup, public links,
collaboration and remote fax are out of scope. Local backup, print and sharing
an exported file are in scope. Reference: [features](https://www.camscanner.com/),
[workflow FAQ](https://www.camscanner.com/faq) and [Android listing](https://play.google.com/store/apps/details?id=com.intsig.camscanner).
This inventory reflects public descriptions and the Cam Lab source. Feature
availability in proprietary paid builds or regional editions is not exhaustive.

**Status**: “present” means a code path exists, not that it passed on every
device. “Partial” means a material limitation. “Check” means platform, output
quality or implementation still requires verification. Do not mark these as
done for a release based on a button, a static check, or a compile alone.

| Local workflow | Android | Windows | Web |
|---|---|---|---|
| New scan, gallery/file import, multi-page capture | Native camera and imports; hands-free capture needs device QA | File/folder import; live camera parity not established | Browser camera/import; browser permissions and orientation need QA |
| Crop, deskew, rotate, reorder, filters and batch work | Present; measure crop/filter quality | Present; measure crop/filter quality | Present; measure crop/filter quality |
| ID front/back, book splits, whiteboard, batch document, QR | Modes exist; verify each and special-purpose behavior | ID and core imaging exist; check other modes | Modes/tools vary; check browser flow for each |
| Document library, folder, search, favorites, trash, PIN | Present; test migration and restore | Present; test migration and restore | Local browser storage; test quota/restore and private browsing |
| OCR in Bengali and English, editing, copy and TXT | Shared recognition paths; validate with shipped models | Offline OCR path; validate packaged models and language fallback | Actual OCR requires engine and language assets; test first load and repeat offline use |
| Editable Word/Excel output from OCR | Real DOCX/XLSX; preserves text, not page layout or exact tables | Real DOCX/XLSX from OCR Studio; not layout reconstruction | Check available tools; native Office conversion parity not established |
| Export scan to PDF/images, print and local file sharing | Present; normal image PDF is not a searchable scan | Present; verify output variants and installed printers | Present; test browser download/share/print compatibility |
| Search and copy text from an exported scan PDF | Normal scan export missing an OCR layer | Normal scan PDF is image-only; searchable PDF not implemented | OCR-layer path; verify Bengali, English, page alignment and viewer compatibility |
| PDF import, merge, split, reorder, delete and compress | Existing bitmap flow can lose source text/metadata; verify input limits | Verify each tool and source preservation | Verify each tool and source preservation |
| PDF annotation, signing, watermark and password protection | Basic image signing/watermark; full existing-PDF editing and protection not established | Check real PDF annotations, encryption and signature behavior | Check actual encryption, annotation and existing-PDF signature interoperability |
| PDF ↔ DOCX/XLSX/PPTX, layout and tables, editable PDF text | Missing or partial; OCR export and HTML slides are not parity | Missing or partial | Missing or partial |
| NID/ID photo templates, passport photos and print dimensions | Present; verify physical print scale at 100% | Present; verify physical print scale at 100% | Present; verify browser print scale at 100% |
| HD cleanup, shadows, glare, finger marks, creases, stains, bleed-through, screen moiré | Some filters exist, quality and remaining cleanup modes open | Some filters exist, quality and remaining cleanup modes open | Some filters exist, quality and remaining cleanup modes open |
| Object counting, measurement, long screenshots, high-volume scanning, exam/worksheet tools | Basic counting and long-image tools; remaining modes and throughput open | Check or missing | Check or missing |
| On-device translation, tamper detection and photo restoration | Photo restoration exists; translation and credible detection not established | Photo restoration exists; translation and credible detection not established | Check; must not transmit the document to claim offline support |
| Local export/restore; no hosted sign-in or sync | Local backup supported | Local storage/backup; validate restore | Local backup; initial dependency downloads are distinct from hosted document storage |
| Permissions, large files, empty states, accessibility, keyboard, errors and data loss | Device tests required | Windows tests required | Browser matrix and mobile browser tests required |

## Release gates

1. Install APK and Windows app, and open the website in Chrome and Firefox.
   Exercise a fresh install/profile and an upgrade with existing local documents.
2. With internet off, scan/import a Bengali and English fixture, fix crop/rotation,
   apply a filter, reorder two pages and verify the same text in OCR and DOCX/XLSX.
   On web distinguish first-load dependencies from offline use after loading.
3. Use the exact same printed sheet to verify camera off/on, one shot per page,
   no capture without a document, deliberate batch capture and explicit shutter.
4. For every searchable PDF export, extract/search/copy a Bengali and English
   phrase from **each** page in at least two viewers; verify no hidden text from
   a different page after crop/reorder/delete, and leave a scan without OCR image-only.
5. Verify PDF operations with password-protected, mixed-size and born-digital
   PDFs. Confirm whether text, page order, metadata and annotations survive or
   explicitly warn that the output is rasterized.
6. Print the ID layout at actual size and measure it. Verify permissions,
   progress/errors, keyboard/screen-reader access, low storage and safe restores.
7. Run `node scripts/check-parity.mjs` and a non-publishing build of both native
   applications. Passing a build does not replace the device and output tests.

Do not merge, update the website or publish new native downloads as a
complete parity release while these material gaps remain.
