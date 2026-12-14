# Phase 2 — first capture and data-preservation changes

Starting point: [Phase 1 documentation and CI](https://github.com/menajpal-design/camlap/actions/runs/49358128913), all three automated jobs passed. The current slice is limited to camera availability and the document-preservation issues reproduced in the baseline. It does not complete the camera/AI/batch acceptance matrix, full native PDF editing, or the V2.0 release.

## Android

Camera entry keeps the real scanner and manual image import available when it cannot use the camera. The availability policy distinguishes permission/retry states, device availability, preview/capture fallback without live analysis, and genuine detection evidence. This does not imply a learned estimate in a heuristic path or accuracy on a physical handset. Host policy checks and an APK build are separate from device camera acceptance.

## Web

The existing PDF placeholder must not be counted as an imported document. Use the original local PDF where available and distinguish a read-only preview from a durable library import. Preserve legacy document and trash metadata during migration; report failed or conflicting writes instead of silently losing documents. Existing filename-only placeholders contain no recoverable PDF bytes; re-open the original file where one is still available.

## Windows

Stage replacement pages and validate them before publishing a committed index. Preserve existing paths, identifiers and previous page generations when a save fails; make the failure visible. Retention cleanup, file-system differences and any backup/restore change require separate coverage. A Windows CI build is not equivalent to a long-running live-app or print test.

## Reproduce checks

- Android: `sh android/tests/host/test-camera-availability.sh` and `sh android/tests/host/test-auto-capture.sh` plus the native APK build. Real camera and phone permission UX still require device tests.
- Web: `node js/tests/storage-preservation.cjs` through Playwright and the local HTTP server used by verification. It exercises 21 active and 16 trash records, legacy migration and reload, an injected transaction error, backup/retry, stale-tab protection and untouched bytes for an offline-opened two-page PDF. Existing offline OCR/PDF/Office regressions remain part of the workflow.
- Windows: `dotnet run --project desktop/tests/vault/VaultSmoke.csproj --configuration Release`; the smoke tests exercise the production filesystem transaction with injected failures and an abruptly terminated child. The Windows job additionally calls the true bitmap encoder and validator. No live WinForms session or power-cut guarantee is claimed.

### Migration

No release APK, EXE or PWA is published from the V2 work branch. Web legacy keys are retained; close other old-version tabs and verify the upgraded library before deleting any old backup. Do not expect original PDF bytes to reappear for documents the old app only stored as a placeholder. Windows old page files are intentionally retained after saves, so repeated saves may cost more disk space until a tested cleanup policy exists. Existing backup restore is not yet a complete verified transaction and is tracked separately.

## Second slice: ordered import and browser boundary verification

Android camera/gallery imports prepare one input at a time and show progress,
failures and cancellation. A stopped or superseded import cannot append stale
results; previously accepted pages remain in the current editor. This is not
a resident-memory or on-disk originals migration. The existing Android PDF
preview still rasterizes only the first 30 pages and now discloses that limit.

Chromium executes the two repository ONNX document-boundary models with a
pinned ONNX Runtime and no access to external hosts; routed runtime files come
from disk, and the models come from the local origin. The synthetic baseline
checks three generated pages against known corners and verifies no detection
on an empty desk. The edge check starts from neural estimates, refines corners
against the original inference frame, and only adopts a nearby four-sided
alternative with stronger border evidence. On the initial local run, the
largest corner error of the perspective fixture fell from 11.99% to 1.07% of
the frame diagonal; the other two fixtures were within 1.35%. Inference took
137–218 ms on that run (not a device FPS benchmark). The regression gate is
5% in these three fixtures. It does not establish general accuracy, physical
camera performance, or performance in Firefox, Safari, Android or WinForms.

To run the Chromium check, start the local HTTP server and prepare dependencies
as in `.github/workflows/verify-offline-parity.yml`, then run
`node js/tests/live-document-boundary.cjs`. The Android queue policy tests
run with `sh android/tests/host/test-ordered-scan-import.sh` on JDK 17.

The browser batch picker and camera queue process accepted files in order and
retain the successful pages when another input fails. Closing a session or
starting a new import prevents late results from entering the new session.
The browser enforces limits instead of decoding arbitrarily large batches at
once; this does not prove stable memory on every supported device. The
Playwright fake camera verifies order and stale close/reopen handling, not
real video quality or physical camera permissions.

The browser's optional offline pack now includes the two bundled ONNX models
and their pinned WebAssembly runtime. Cold-reload tests explicitly turn the
browser network off and require both real model sessions to start. Users with
the previous OCR/PDF pack can prepare again to add the new files; existing
OCR/PDF cache entries are retained. Optional large remote models are not part
of that offline readiness claim.

Windows restore validates backup contents and merges with one index
publication. Existing document IDs are skipped and reported. Unindexed
collisions are preserved by remapping the incoming IDs. The local settings
and Master PIN are never taken from the backup; locked incoming documents
require a local PIN and retain their locked state. Fault and abrupt-process
tests cover preservation before and after publication. Unindexed recovery
files are intentionally not automatically deleted.
