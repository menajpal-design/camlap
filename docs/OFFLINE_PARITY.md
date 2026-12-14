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
| OCR in Bengali and English, editing, copy and TXT | Shared recognition paths; validate with shipped models | Offline OCR path; validate packaged models and language fallback | Opt-in offline asset pack; first download requires internet; cold offline reload and bilingual OCR passed in Chromium |
| Editable Word/Excel output from OCR | Real DOCX/XLSX; preserves text, not page layout or exact tables | Real DOCX/XLSX from OCR Studio; not layout reconstruction | Real DOCX/XLSX; editable text, tabs as Excel columns, not original layout |
| Export scan to PDF/images, print and local file sharing | Present; normal image PDF is not a searchable scan | Present; verify output variants and installed printers | Present; test browser download/share/print compatibility |
| Search and copy text from an exported scan PDF | Offline selectable OCR export; Bengali/English extraction and search verified outside device | Offline selectable OCR export; Bengali/English extraction and A4 alignment verified via native backend on Linux | Offline Chromium OCR and bilingual extraction verified; Firefox and mobile browsers pending |
| PDF import, merge, split, reorder, delete and compress | Existing bitmap flow can lose source text/metadata; verify input limits | Verify each tool and source preservation | Verify each tool and source preservation |
| PDF annotation, signing, watermark and password protection | Basic image signing/watermark; full existing-PDF editing and protection not established | Check real PDF annotations, encryption and signature behavior | Check actual encryption, annotation and existing-PDF signature interoperability |
| PDF ↔ DOCX/XLSX/PPTX, layout and tables, editable PDF text | Missing or partial; OCR export and HTML slides are not parity | Missing or partial | Real PPTX with a scan image per slide; original PDF layout and editable PDF text still unsupported |
| NID/ID photo templates, passport photos and print dimensions | Present; verify physical print scale at 100% | Present; verify physical print scale at 100% | Present; verify browser print scale at 100% |
| HD cleanup, shadows, glare, finger marks, creases, stains, bleed-through, screen moiré | Some filters exist, quality and remaining cleanup modes open | Some filters exist, quality and remaining cleanup modes open | Some filters exist, quality and remaining cleanup modes open |
| Object counting, measurement, long screenshots, high-volume scanning, exam/worksheet tools | Basic counting and long-image tools; remaining modes and throughput open | Check or missing | Check or missing |
| On-device translation, tamper detection and photo restoration | Photo restoration exists; translation and credible detection not established | Photo restoration exists; translation and credible detection not established | Check; must not transmit the document to claim offline support |
| Local export/restore; no hosted sign-in or sync | Local backup supported | Local storage/backup; validate restore | Local backup; initial static asset downloads never include documents |
| Permissions, large files, empty states, accessibility, keyboard, errors and data loss | Device tests required | Windows tests required | Browser matrix and mobile browser tests required |

## Latest verification
- Hosted baseline: Windows build passed. The previous hosted browser and Android APK
  jobs stopped in their environment setup; the workflow corrections have not run
  on GitHub yet.
- Local Android debug APK compiled with Temurin 17, Android API 34 and Build
  Tools 36. Its signature, launcher, ARM runtime libraries and both embedded
  OCR languages passed packaging verification. Host-side PDF, Office and
  auto-capture tests passed. Installation and camera testing on a phone are
  still pending. The production large-model download job was not run locally.
- Integration of these changes on main does not certify complete feature parity.
  Windows-targeted compilation and native-backend extraction do not replace
  Windows GUI or device acceptance.
- Full PDF editing with source preservation, Office layout reconstruction/PPTX,
  extra scan modes and image-cleanup acceptance remain open across platforms.
  Hardware acceptance and a multi-browser pass are also required.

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

Do not present any integration or package as a complete parity release while
these material gaps remain.
