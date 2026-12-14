# Book scanner: review the gutter before splitting

The reviewed split does not invent or restore missing text. It creates two ordered pages from the user's scan and keeps the source photo or prior document intact. Position the gutter manually when a spine suggestion or midpoint is not accurate.

| Platform | Implemented review and verification |
| --- | --- |
| Android | The editor's manual Book action previews an adjustable gutter before appending two crops after the unchanged spread. It supports vertical/horizontal splits and reversed reading order, and rejects stale edits or oversized inputs. Patterned host fixtures verify complete source coverage and no duplicate pixels for both axes. The existing automatic capture path is unchanged. |
| Web | A local image or single camera capture opens an offline review with an adjustable seam and optional gutter trim. Cancel does not save anything. Confirmation saves left then right together, each with its own editable source crop; the complete input spread remains in preview only. The cold-offline browser test verifies actual file selection, cancel, saved page dimensions and source landmarks, correct order and an unrelated document staying unchanged on reload. |
| Windows | The Book action supports a separate full-spread import, movable top and bottom gutter points, preview and selectable reading order. A conservative spine suggestion can abstain. Export creates a new two-page PDF; the editor can instead insert derivative pages alongside the original. Synthetic tests verify noncentral and slanted splits, exact working-copy pixel coverage, white padding and abstention. Windows GUI and live camera interaction are not tested here. |

This is verified **page splitting**, not general book curvature flattening. Android's existing heuristic no longer forces a remap for flat or insufficiently supported inputs and refuses without saying it applied a correction. The confidence gate is tested independently; the native remap's output and real curved-book benchmarks remain unverified. Open books with text obscured at the binding need another capture rather than invented pixels.
