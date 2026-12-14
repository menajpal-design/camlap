# Cam Lab V2.0 implementation checklist

Baseline: [`e0432c2755f7df89b9bc8959776ee0392005021d`](https://github.com/menajpal-design/camlap/commit/e0432c2755f7df89b9bc8959776ee0392005021d). Work on `camlab/v2-upgrade`; phase commits must keep the prior green paths and must not trigger production publishing. A checked implementation item requires runtime evidence. See the three platform audits and the baseline report for what currently exists.

## Phase 1 — inventory, tests, release blockers

- [x] Pin source SHA and separate the upgrade branch from production.
- [x] Complete the 20-row matrix from source and record build/test coverage per platform.
- [ ] Establish licensed or consented test photos and ground truth. Commit only synthetic/redistributable images, never customer ID or portraits. Track Bengali and English transcription, page corners, table cells/spans, background/foreground masks, accepted corrections and expected dimensions separately.
- [ ] Replace or establish provenance for every distributed graphic and asset of uncertain origin; Cam Lab identity and independently written source only.
- [ ] Resolve the legacy public debug signing key before calling the package a professional production release. Document the compatibility impact of changing keys for existing sideloads, then provide an authorized recovery/export-and-restore workflow; never silently require an uninstall.
- [ ] Pin and hash release inputs, verify license texts and weight-specific provenance, and add capability-based fallback tests with missing/corrupt assets.

## Phase 2 — capture and non-destructive editing

- [ ] (1) Accessible camera controls across supported devices: mode, shutter, torch where supported, import, grid, review/delete, camera permission denied, fallback with no camera. Single capture through editor; cancel must not create a document.
- [ ] (2) Use an actual detector for live preview and a quality-gated fallback. Verify normalized quadrilateral accuracy under glare, mixed illumination, tilt, dark backgrounds, and hand motion, with end-to-end p50/p95, stability and false-capture counts. Never report a heuristic-only result as neural inference.
- [ ] (3) Recompute capture-space corners, validate coordinates and quadrant order, support manual corner reset/edit before perspective transform; test EXIF, orientations, crop bounds and skip cases.
- [ ] (7) Bounded background queue with cancellation, backpressure and duplicate detection. Batch review and reorder must not mutate original captures. Test rapid capture, background/foreground, invalid file, cold startup and save/reopen.
- [ ] (All) Immutable source + versioned edit recipe; implement crop/filter/rotation undo/redo, then add restore and annotation operations without putting full images into quick undo history. Use existing stores with versioned, rollback-safe migrations.

## Phase 3 — quality and full-resolution pipeline

- [ ] (4) Align Magic Color behavior across native/web using synthetic and real fixtures. Measure background residual shadow and signal retention in faint text, colored logos, signatures and stamps. Expose original and strength controls.
- [ ] (5) Separate bounded previews from full-size exports; retain lossless originals. Prevent silent downsampling, report delivered pixel dimensions, and add a low-memory path with strip/tile processing if needed.
- [ ] (6) De-shadow and remove fingers conservatively. Support a manual protect/remove brush, undo, export preview and an uncertainty state; never fill over printed text with generated text. Compare changed pixels against supplied masks.
- [ ] Run builds for all three targets and test repeated large-image operations for peak memory, leaks and latency.

## Phase 4 — recognition and structured export

- [ ] (8) Score Bengali, English and mixed OCR separately using character/word error rate and reading order; test numerals, conjuncts, tables and faint text offline on clean install conditions supported by each target.
- [ ] (9) Use positioned blocks and word boxes to emit editable paragraphs, columns, headings, images and tables. Check round-trip text and geometry in independent Office readers. Mark unsupported layouts, do not claim an image plus OCR textbox is layout parity.
- [ ] (10) Detect ruling and whitespace-driven tables with row/column boundaries and spanning cells; expose manual correction. Validate editable Unicode cells, merged ranges and literal formula-like content independently. Never guess missing cells.
- [ ] (11) Compare small licensed translation models for Bengali and English and additional validated languages. Allow opt-in local packs with exact hashes and no mandatory paid endpoint; keep source text beside translation and flag ambiguous output.
- [ ] (12) Restoration benchmark against known originals. Use conservative denoise, deblur and contrast plus user mask; do not synthesize damaged/illegible text. Retain the original.
- [ ] (13) Benchmark real local object detector on labeled representative objects, including contacts and overlap. Return detections with confidence and let users add/remove local markers; document unsupported classes.

## Phase 5 — document and studio tools

- [ ] (14) PDF page insert/merge/extract/reorder/rotate/split, compression and password handling without corrupting/searchable layer loss. Add round-trip fixtures, existing encrypted files and malformed file handling.
- [ ] (15) Detect spread gutter and separate the pages, fix order, then dewarp each half; test left/right crop, curved baselines, border text and manual correction.
- [ ] (16) Test each ID face import/replace/crop/rotate, one- and two-side layouts, digital size and 100% physical print. Never alter ID contents.
- [ ] (17) Background-only mask with edge correction, white/blue/custom, exact size, configurable DPI and file-size cap. Keep originals, no automatic retouch/clothing changes; label constraints that request a smaller file at the same dimensions.
- [ ] (18) A4 portrait/landscape, adjustable margins and gap, cut marks, last-used settings and unclipped PDF print; reject impossible combinations, never silently shrink. Measure with a ruler at 100% on selected print drivers.
- [ ] (19) Pressure where available, stroke thickness/color, undo/redo, transparency preview, standalone PNG and PDF placement; compare alpha separately.
- [ ] (20) Highlights, ink, text notes and shapes with document/page coordinates, editing and deletion, persistence and explicit flatten/export behavior. Test PDF reopening in an external viewer.
- [ ] Build each target and add round-trip and accessibility tests at entry points.

## Phase 6 — integration and release

- [ ] Verify existing documents, folders, trash, page order, settings and exports across update, and rollback from interrupted migrations; add fixture-based migration notes. Keep app IDs, paths, locale compatibility and user decision on signing migration.
- [ ] Web: Chromium and Firefox/Safari support matrix, browser permission and installation flows, offline only after verified runtime cache preparation where needed, keyboard and storage failure.
- [ ] Android: real ARM handsets (budget/high-memory, minimum/target SDK), CameraX permission and lifecycle, air-gapped model use, printed size and in-place migration.
- [ ] Windows: on physical Windows webcam, scanner/import, WinForms accessibility, OCR, 100% print and single-file start without a developer SDK. Do not equate Linux or CI compile to handset/Windows UX validation.
- [ ] Compare p50/p95 latency, peak memory, model cold-start and install sizes on named hardware using pinned fixtures; record failures and false positives. New features are not “done” without evidence.
- [ ] Verify signed APK, Windows EXE and PWA smoke, security and licensing gates, changelog, feature matrix, architecture, migration notes, model inventory, test report and limitations. Submit the reviewed V2.0 pull request; no independent push to production.
