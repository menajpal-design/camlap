# Cam Lab V2.0 — Phase 1 baseline

Source: [e0432c2755f7df89b9bc8959776ee0392005021d](https://github.com/menajpal-design/camlap/commit/e0432c2755f7df89b9bc8959776ee0392005021d), tree `a768c8162924403d9b0972a4aa4cfd099502ff04`; V2 work branch `camlab/v2-upgrade`. This is the existing v6.85.2 product, not a V2.0 build.

| Baseline check | Result and scope |
|---|---|
| [Android, Windows and Web verification, exact main commit](https://github.com/menajpal-design/camlap/actions/runs/49356461341) | Android APK/JVM fixtures/signature and bundled languages; Windows test EXE publish and artifact upload (no GUI smoke); Chromium real OCR, editable Office and offline export. Compile/export success does not prove camera quality, hardware usability or printed dimensions. |
| [Release workflow, exact main commit](https://github.com/menajpal-design/camlap/actions/runs/49356461654) | APK (435,675,748 bytes) and Windows EXE (364,418,832 bytes) both built and published for v6.85.2. Asset timestamps were verified against GitHub's release metadata. The latest release link is moving, not proof of V2.0. |
| Android local `gradle -p android --offline ... :app:assembleDebug :app:testDebugUnitTest` | Build passed on Temurin 17/Gradle 8.7, SDK 34, Build Tools 36 with cached dependencies. The Gradle unit test task reported NO-SOURCE; the separate shell/JDK fixtures are the actual host regression coverage. Build itself took 13 s for the warmed checkout in the measured run. |
| Android local `python3 scripts/verify-android-apk.py ...` | APK signature verified; app ID `com.camlab.studio`, versionCode 7 / v6.85.2, launchable activity and bundled Bengali/English OCR checked. Local debug package lacks the production-only large detector models. |
| Android local `sh android/tests/host/test-{auto-capture,document-whitening,passport-sheet,searchable-scan-pdf}.sh` | Four standalone scripts each passed three times. Linux host median wall (compilation included): auto-capture 0.737 s; whitening 1.526 s; exact layout 0.564 s; searchable export 1.600 s. Host timing is not handset speed; no claim about p95, RAM or inference latency. |
| Local `node scripts/check-parity.mjs` | Static checks passed (16 JS scripts, 11 Android layouts). Not runtime parity. |
| Physical device, printer and long-running performance | Not verified: camera framing/permissions/lifecycle on Android, Windows GUI and webcam, 100% physical print, original portrait edge accuracy, live detector IoU/failure rate, mobile memory and compatibility, real PDFs/book/handheld paper with ground truth, Firefox/Safari and browser install interoperability. |

## Priority findings

1. The browser PDF import records a fabricated preview instead of retaining the actual PDF. The browser audit reproduced it with a valid two-page synthetic PDF. The same audit confirmed save/reload drops the 21st document and 16th trash item; this is not batch parity.
2. Windows vault changes can remove previous page files before replacement is validated. Restore and collisions need staged verification with old files retained. These are release blockers even though platform builds are green.
3. Android ID geometry and native whitened fixtures are tested, not physical capture/printing. Like Windows and Web, document operations must retain originals. Editable Office payloads are verified, not source-layout reconstruction or structural table recognition.
4. V2 production acceptance also requires verified release identity and asset rights. See the [architecture notes](ARCHITECTURE.md) and [model inventory](MODELS.md).

## Fixture evidence and gaps

- Exercised: synthetic Bengali/English OCR and searchable PDFs; faint strokes, hard shadows and stamps in synthetic whitening; camera gate state machine; exact 1.48 × 1.98 inch passport and ID layout geometry; literal spreadsheet cells, real OOXML and disconnected Chromium after offline provisioning.
- Not covered as end-to-end device scenarios: real camera inputs and books, real portrait masks, professional legal/document fidelity and output from several print drivers. Physical ID test material should be fictional or consented and sanitized. Do not use customer scans as test assets by default.
- No baseline numerical CV/OCR accuracy targets are defensible until corpus, ground truth and test device metadata exist. Report median/p95 after cold/warm runs, OCR CER/WER by language, corner and mask quality/false capture, actual payload sizes, and failed cases separately.
