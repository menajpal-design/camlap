# Web: standalone transparent signature PNG

Open **Tools → সিগনেচার**. Finger, mouse, pen or keyboard drawing works without opening or importing a document. Tab to the drawing area if needed, move with arrow keys, and press Enter or Space to start/finish a keyboard stroke. Escape cancels a keyboard stroke. Use the named controls to undo, redo, clear, erase ink to transparent pixels, or download. White is only the pad's CSS background. The signature is session-only and not saved to the library; the separate document-stamp action is not part of standalone download and is a visual mark, not a cryptographic signature.

The 900 × 400 backing raster keeps a constant aspect ratio as the display narrows. Download trims to the full nonzero-alpha ink bounds, adds eight transparent pixels on every side, and does not resample. Ink already outside the drawable surface is not recoverable. Empty drafts do not create a file. Signature undo/redo stores up to twelve completed operations, independent of document-markup history. The clear action can be undone; branching with a new stroke discards redo.

Run locally using the project's Playwright/Chromium and pinned offline runtime fixtures:

```sh
CAMLAB_TEST_URL=http://127.0.0.1:48121/ \
CAMLAB_RUNTIME_DIR=/path/to/pinned/runtime-fixtures \
CAMLAB_TEST_CHROMIUM=/path/to/chromium \
node js/tests/signature-png.cjs
```

The 390 × 700 Chromium touch gate prepares the normal offline pack, shuts its warm tab, blocks network transport and opens a cold tab with an empty library. Touch ink reaching the leftmost backing pixel plus keyboard blue ink downloaded as a genuine 607 × 305 RGBA PNG. The decoded alpha/opaque RGB comparison found zero mismatches and no ink in the added margin; 1,734 antialiased alpha pixels and 1,024 opaque blue pixels survived. Undo/redo, Escape, clear, transparency/erasure and empty download refusal are tested, as are unchanged independent library data and no draft after cold reload. No physical phone/pen or other browser was tested.
