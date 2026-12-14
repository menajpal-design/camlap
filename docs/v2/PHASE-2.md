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
