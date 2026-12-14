# Cam Lab V2.0 — Phase 1

This records the existing product against the 20 requested features. It is not a V2.0 release. It also separates features implemented in source from behavior demonstrated in automated tests. Tests do not imply full feature parity or validate physical devices.

- [20-feature matrix](FEATURE-MATRIX.md)
- [Implementation and acceptance checklist](CHECKLIST.md)
- [Exact-commit baseline and regression evidence](BASELINE.md)
- [Architecture, storage and migration constraints](ARCHITECTURE.md)
- [Model and licensing inventory](MODELS.md)
- Platform evidence: [Android](android.md), [Web](web.md), [Windows](desktop.md).

**Highest priority:** protect existing documents before increasing batch size or allowing destructive edits. Eliminate sample/placeholder results for real imports, make failed writes visible, test immutable originals and rollback, and qualify release signing and asset provenance. Follow the requested capture → quality → recognition → tools → integration sequence, with storage safety and honest capability labels as prerequisites rather than scope to defer.

## In-progress upgrade evidence

- [Phase 2 capture, offline detection, and preservation](PHASE-2.md)
- [Phase 3 whitening and original-source slice](PHASE-3.md)
- [Web real-camera SmartDoc benchmark](SMARTDOC.md)
- [Phase 4 offline translation model shortlist](TRANSLATION-EVALUATION.md)
- [Phase 4 editable structure and grid OCR](PHASE-4.md)

- [Passport photo exact-size print layout](PHASE-5-PASSPORT-PRINT.md)
- [ID card front/back fixed-size print](PHASE-5-ID-PRINT.md)
- [Reviewed book-spread splitting](PHASE-5-BOOK.md)
- [Non-destructive editing and export tools](PHASE-5-EDITOR-TOOLS.md)
- [Web artwork provenance and limits](WEB_ARTWORK_PROVENANCE.md)
- [Verified optional AI object counting and manual shadow correction](PHASE-4-AI-SAFETY.md)

For Android release readiness, see the [backup and migration gate](ANDROID-MIGRATION.md).

Additional evidence: [offline Web object count](WEB_LOCAL_OBJECT_COUNT.md), [book dewarp refusal benchmark](benchmarks/uvdoc/REPORT.md), and [Android native PDF feasibility (host only)](android-pdf-qpdf/README.md).

[Physical QA, migration, signing and production release gates](RELEASE-GATES.md)
