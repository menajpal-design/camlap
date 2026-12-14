# ID Card Studio: exact front/back copies on A4

Use this to reproduce the front and back of a card you already have, not to create or edit identity information. The output is a single portrait A4 PDF with ID-1 slots of **85.60 × 53.98 mm**. Place the front and back side by side or stacked. Print on A4 at **Actual Size / 100%**, not Fit to Page. A printer's hardware limits and driver can still affect the printed result.

| Platform | Behavior and evidence |
| --- | --- |
| Android | The existing front/back editor retains originals for in-session reset. Its PDF and print adapter now draw each selected side into its own physical slot instead of scaling a combined preview JPEG. Images aspect-fit into the slots; unmatched scans can leave white padding. Host checks cover both arrangements, single-side selection, aspect fit and physical dimensions. The debug APK builds, but native PDF bytes, camera and physical print were not tested on a handset. |
| Web | Original is the default; enhancement filters are recalculated from the imported source, and Original restores unfiltered pixels. Exact-size A4 PDF slots are positioned individually; aspect mismatches are padded rather than clipped. A cold-offline Chromium test uploads two synthetic sides, verifies non-destructive filtering, and measures both downloaded PDFs' individual placements. |
| Windows | The ID-1 PDF action writes two distinct lossless images as fixed-size slots, rejects clipped layouts and asks for a suitable crop/rotation if the input ratio is outside tolerance. Source files are unchanged, and either side can be reset. A regression generates both layouts. Independent PDF inspection verified the page box, gap, image positions and color data. A Windows runtime UI/printer test is still outstanding. |

Neither this change nor its tests involve real identity records. It does not claim full automatic card boundary detection or feature parity with other scanners.
