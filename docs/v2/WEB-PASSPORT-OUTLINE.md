# Web Passport Studio: manually protect a portrait

Use **নিজে সীমা এঁকে পটভূমি বদলান** (draw your own outline) when a plain background cannot be isolated. Trace one person, leave a little room around the face, hair, and clothing, choose a color, preview, then confirm. Touch or click to add points. With focus on the picture, use arrow keys to move the cursor, Shift for single-source-pixel movements, and Enter/Space to place a point. Undo removes the last point; Cancel or Escape preserves the previous studio result. The existing original-background comparison and Reset remain available. Preview on its own does not change downloads or print.

The supplied polygon, plus a three-source-pixel outward guard and every edge pixel touched by it, protects the original opaque RGBA values. Unprotected pixels become transparent over the requested opaque color. The mode bypasses portrait color/smoothing adjustments and synthetic outfits so that a background change alone does not recolor the subject. No photos or masks are persisted or transferred; no new library, model or runtime pack is needed. Normal crop rotation and sizing can resample pixels, and JPEG/PDF compression changes raster values; exact sample preservation is measured at the native mask before those transformations. Verify hair/clothing edges before downloading. This is not automatic subject identification, fine hair matting, background scene recovery, or certification for official submissions.

The mode refuses cross/touch/backtracking outlines, out-of-bounds or repeated points, small or almost full-frame regions, transparency, too few/too many points, and changed photos. The maximum is 4 MP, neither dimension over 4096 px, with a minimum 80 px per side. The fixed guard can intentionally leave a narrow part of the old backdrop near the outline; it favors keeping portrait detail over aggressively trimming it.

## Browser regression

Serve the checkout locally; use the existing pinned Playwright Chromium and offline runtime fixture directory.

```sh
CAMLAB_TEST_URL=http://127.0.0.1:48121/ \
CAMLAB_RUNTIME_DIR=/path/to/pinned/runtime-fixtures \
CAMLAB_TEST_CHROMIUM=/path/to/chromium \
node js/tests/passport-outline.cjs
```

The gate installs the ordinary offline pack using pinned test assets, closes the setup tab, starts a new tab with transport blocked, enters the actual Studio, uploads a 320 × 400 opaque synthetic textured scene, places touch and keyboard points, checks invalid/undo/cancel/stale handling, and confirms the real preview and download paths. Native source inspection counts 63,828 unchanged opaque pixels, 64,172 transparent outside pixels, and zero altered retained or mixed-alpha pixels. A garment with exactly the same RGB as a background stripe is retained inside the guide. The downloaded PNG has observable custom blue, face and clothing regions. The actual A4 PDF uses the existing page geometry, separately covered in passport-print.cjs. Chromium used a 390 × 700 touch viewport; physical phones, browser variants and printer output were not measured.
