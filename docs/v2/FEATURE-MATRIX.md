# V2.0 feature matrix at the baseline

“Tested subset” means a subset has fixture evidence; it does not mean the full requirement is done. “Partial” means shipped code exists but acceptance is incomplete. “Missing” means the requested workflow or kind of implementation was not found. No row is accepted on all three targets.

| # | Requirement | Android | Web | Windows |
|--:|---|---|---|---|
| 1 | Professional camera | Partial: CameraX modes, live guide, editor; hardware usability pending | Partial: real browser camera and import; capability/accessibility validation pending | Missing live capture; files only |
| 2 | Accurate real-time AI document edge | Partial: neural plus heuristic and tested stability gate; accuracy not measured | Partial: Web ONNX with availability/fallback constraints; no live accuracy benchmark | Partial: ONNX on stills, no live pipeline |
| 3 | Automatic crop/perspective | Partial: detection and four-point warp, manual correction | Partial: neural/classical detector and editable corners/warp | Partial: manual quad warp; quick path uses a separate rectangle heuristic |
| 4 | Magic Color | Tested subset: native whitening synthetic shadows, faint strokes and stamps | Partial: enhancement algorithms; equivalent color/ink fixture acceptance missing | Partial: illumination/contrast pipeline, no preservation fixture |
| 5 | Full-resolution HD | Partial: import/processing caps; preview and original requirements not assured | Partial: canvas cap/downsampling; original pixels not assured | Partial: source downscaled, working JPG saved |
| 6 | Shadows/fingers/manual repair | Partial: shadows and manual tools; no verified finger-aware repair | Partial: heuristic paint/repair and correction; no reliable occlusion masking | Partial: shadow/filter and erasing; no finger repair workflow |
| 7 | Fast asynchronous batch | Partial: CameraX batch and tested gate; end-to-end memory/throughput pending | Partial: batch/pipelines; source I/O and mobile memory limits | Partial: multi-file batch; synchronous UI paths, no bounded capture queue |
| 8 | Advanced offline Bengali/English OCR | Tested subset: actual bundled languages, native OCR path, PDF text-layer fixture | Tested subset: genuine disconnected Chromium Bengali/English recognition and searchable export after provisioning | Tested subset: bundled assets and independently validated text-layer output; Windows OCR/UI offline verification still needed |
| 9 | Layout-preserving editable DOCX | Tested subset: native editable document; layout reconstruction not present | Tested subset: editable Unicode DOCX; layout reconstruction not present | Tested subset: editable text DOCX; no layout fidelity |
| 10 | Table structure/editable XLSX | Tested subset: real editable cells; no verified geometry/spans | Tested subset: actual XLSX cells; no robust table structure recognition | Tested subset: real XLSX row/text; no table boundaries |
| 11 | Multilingual AI translation | Missing | Missing AI; small fixed glossary is not translation | Missing |
| 12 | AI document restoration | Missing learned restoration; heuristic restoration exists | Partial: heuristic restoration, no validated neural document restoration | Partial: histogram/denoise and FX, not learned restoration |
| 13 | AI object detection/counting | Partial: actual heuristic count and hand correction, not learned detection | Partial: components/manual markers, not general ML | Partial: contours and manual centroid edit, not ML |
| 14 | Professional PDF editor | Partial: scanner PDF and page tooling; structural fidelity not established | Partial: export and selected tools; library PDF import placeholder confirmed | Partial: scanned-bitmap editing and PDF copy/open, not PDF-native |
| 15 | Book splitting/dewarp | Partial: split/heuristic dewarp; curved/corrected page test missing | Partial: split/heuristic dewarp; no independent quality fixture | Partial: fixed split + heuristic dewarp |
| 16 | Accurate ID front/back | Tested subset: one/two-side exact digital layout; phone/printer pending | Partial: front/back tool; digital/physical fidelity unresolved | Partial: front/back exists; baseline slot is oversized |
| 17 | Passport face/clothes/colors/size/DPI/file cap | Partial: local cutout and custom size/color; no configurable cap or representative portrait validation | Partial: render/change background and size tooling; full identity/cap guarantees missing | Partial: local heuristic matte and preset colors; no exact output metadata/cap verification |
| 18 | Custom A4 and last-used settings | Tested subset: four copies and equal spacing, PDF no silent shrink; adjustable margins and physical test missing | Partial: layout options and cut lines; scale/overflow/recall verification missing | Partial: orientation and fixed marks/margins; silent shrink and no persistence |
| 19 | Signature transparent PNG | Partial: signature drawing/composite; standalone reusable alpha PNG path not accepted | Tested subset: [standalone transparent PNG with trim and undo/redo](WEB-SIGNATURE-PNG.md); physical phone/pen pending | Partial: drawing/composite, no standalone alpha PNG |
| 20 | PDF annotations | Partial: image markup; standard editable PDF annotations not verified | Partial: raster/overlay tools; standard PDF annotation persistence absent | Partial: raster markup; PDF-native annotations absent |

For source file/line references, tests and exact limitations, see the platform reports linked from [Phase 1](README.md).

## Verified subsets added since the baseline

The entries below refine the evidence only; no requirement is marked
complete across platforms.

| # | New verification | Still open |
|--:|---|---|
| 1–3 | Android camera availability policy host test; Chrome uses the bundled models after a cold offline reload and corrects a measured synthetic perspective defect. [18 real camera frames](SMARTDOC.md) were compared against annotations. | Physical handsets/cameras, varied real captures, full manual camera UX, Windows live camera, and non-Chromium browser acceptance. |
| 4 | [Web and Windows whitening](PHASE-3.md) protect faint strokes and stamps in hard-shadow fixtures; Android host fixture remains green. | Real mixed-language forms and printer/hardware review. |
| 5 | Android can export original encoded input in the current editor without rescaling. Web/Windows whitening preserve decoded image dimensions. | Full-resolution edited exports, deterministic reopen from immutable sources, memory measurements and backward-compatible persistence. |
| 6 | Web and Windows hard-shadow fixtures now exercise the actual revised filter. | Reliable finger detection, manually correctable masks, and conservative preservation of source pixels and legible text. |
| 7 | Web fake-camera and picker tests verify order, cancellation and failed input handling; Android host queue checks reject stale results. | Android hardware throughput, physical camera/permission verification and Windows async capture/scan pipeline. |
| 14 | Web opens/downloads original PDF bytes offline as read-only instead of saving a placeholder. | Durable PDF import, PDF-native editing and annotations. |
| 8–10 | [Android/Web preserve recognized text structure in editable Word](PHASE-4.md); Windows derives cells for clear rectangular ruled tables with editable review and XLSX. | Exact layout fidelity, columns and complex tables on all platforms, plus representative handset/browser/native OCR coverage. |
| 17–18 | [Exact passport photo print layout](PHASE-5-PASSPORT-PRINT.md) on Android, Web, and Windows; settings persisted and non-fitting combinations rejected. | Physical printer calibration, handset PDF inspection, and broader ID/studio feature parity. |
| 16 | [Fixed-size front/back ID-1 PDF](PHASE-5-ID-PRINT.md) on Android, Web and Windows; reversible source handling. | Physical print, real camera fixtures and broader card editor parity. |
| 15 | [Reviewed two-page book splitting](PHASE-5-BOOK.md) on all three platforms; conservative Android dewarp refusal. The [UVDoc benchmark](benchmarks/uvdoc/REPORT.md) found unacceptable edge-ink loss, so no new automatic dewarp was enabled. | Robust remap with edge-content protection, natural curved-book benchmarking and hardware/GUI tests. |
| 14, 19–20 | [Native Web PDF notes, Windows transparent signature PNG, Android bounded rotation history](PHASE-5-EDITOR-TOOLS.md). | Full editor and PDF annotation parity on all platforms, physical-device and GUI testing. |
| 1, 19–20 | [Independent Web interface artwork, Android transparent signatures and native Windows PDF notes](PHASE-5-EDITOR-TOOLS.md). | Remaining legacy artwork rights, full PDF editor/annotation parity, interactive device and Windows testing. |
| 6, 11–13 | [Optional local Android, Web and Windows object counting, reversible manual Web shadow correction, truthful Android OCR formatting](PHASE-4-AI-SAFETY.md). | Offline translation, learned restoration, actual finger removal, Android handset and low-memory browser verification, plus broader category accuracy benchmarks. |
| 7–10 | [Shared Android batch orientation, Web ruled-table Excel, Windows editable layout Word](PHASE-4.md). | Handset capture tests, full complex-table parity, multicolumn and exact page-design recovery. |
| 1, 6, 11 | Android editor keeps all existing actions and clears more preview space; Windows selected-light-shadow tool preserves the original, and Web glossary no longer edits OCR. [Cold-offline translation benchmark](translation-benchmark/REPORT.md) excludes the tested model for document fidelity. | Android interactive accessibility and handset testing; shadow selection across diverse paper; finger repair and validated offline translation. |
| 14, 20 | [PDF-native selected-page rotation and Web/Windows region highlights](PHASE-5-EDITOR-TOOLS.md) with separate output and retained searchable text; Windows has an optional preview on eligible systems and retains the coordinate grid; [Web](WEB_PDF_REGION_HIGHLIGHT.md) uses its grid only. Neither performs text selection. | [Android native PDF engine remains a host-only qpdf proof](android-pdf-qpdf/README.md), preview/annotation tools across targets, physical device and broader real-PDF compatibility. |
| 17 | [Identity-protecting passport workflow and single-image PNG/JPEG DPI/byte limits](PHASE-5-PASSPORT-PRINT.md) across targets. Chromium tested the [manual protected outline](WEB-PASSPORT-OUTLINE.md) and physical layout PDF; Windows native tests independently decoded exact output metadata and capped bytes. | Busy-background automatic segmentation is not accepted; broader subject validation, real device/driver and full physical print tests remain open. |
| 14 | [Windows can reorder ordinary PDF pages in a separate searchable copy](PHASE-5-EDITOR-TOOLS.md); decoded streams, marks and previously placed native notes stay attached. | Interactive Windows verification, broader PDFs and comparable Android/Web rearrangement. |
| 1 | [Hosted Windows camera metadata and frame-decoder diagnostic](https://github.com/menajpal-design/camlap/actions/runs/49401590566) enumerated no devices and decoded a prerecorded frame. | No camera was opened; live capture, consent, unplugging and driver/device variations remain unproven. |
| 11 | [Protected-span QA replay](benchmarks/translation-protected-spans/REPORT.md) detected deliberate literal drift but still allowed role-swap and negation counterexamples through the literal check. | No machine translation is authorized by these results; semantic fidelity and device suitability remain open. |
| 4, 20 | [Real app on a 360×480 dp Android emulator screen](../../scripts/android-apk-smoke/README.md) kept White Paper and Save usable, preserved dark ink and red stamp, and reopened the saved whitened page offline. | Actual ARM phones/cameras, varied photos and physical printing. |

[Web mobile editor acceptance](WEB_MOBILE_EDITOR.md) measures crop, whitening, comparison, and persistence at four narrow sizes. Physical mobile-browser QA remains open.

See [release acceptance gates](RELEASE-GATES.md) for physical checks and model limits that the green host/CI tests do not close.
