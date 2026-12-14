# Web mobile editor: preview and primary controls

Measured in Chromium mobile/touch emulation with the same synthetic 640 × 830 document, at zoom 1. Sizes below are the actual rendered preview canvas in CSS pixels. Baseline is `50808ae176bcd61247d98b27025badc5f5d5de52`.

| Viewport | Before | After |
| --- | --- | --- |
| 320 × 568 | 23 × 29 | 214 × 278 |
| 360 × 640 | 106 × 138 | 270 × 350 |
| 390 × 700 | 204 × 264 | 316 × 410 |
| 320 × 480 | 0 × 0 | 147 × 190 |

Before, at 320px the top Save ran 20 px past the viewport and at 320 × 480 the footer Save was below the screen. Soft Paper began at x=357, not wholly visible in any of the four cases, and filter cards were not keyboard controls. Crop was already usable at those sizes and its geometry was not changed.

Now the title can shrink, the image gets the available height, Soft Paper is the third filter beside Original and Magic Color, comparison is visible without expanding secondary tools, and secondary sliders/tools are in a bounded, scrollable panel. In each measured size, Soft Paper, comparison and both Save controls are fully in view and hit-testable; their heights are at least 44px. Filter buttons expose their selected state, sliders are named, and keyboard focus stays inside the active crop or filter stage.

The whitening algorithm is unchanged. Cold offline, the shaded fixture pixel was **160 before → 255 after**, and the new saved page retained 255 at that sample. Comparison did not write to the library; applying another filter returns to the edited preview. Existing unrelated document bytes and OCR were checked after the saves and after reloading. Apply-all is presented only for an explicitly opened, unlocked multi-page document, requires confirmation naming that document, keeps original pages and existing OCR text, and commits a complete batch only when the target is unchanged.

## Reproduce

Serve Web at localhost, use the existing offline fixture environment, and run:

    node js/tests/mobile-editor.cjs

Supported environment inputs: `CAMLAB_TEST_URL`, `CAMLAB_TEST_CHROMIUM`, and `CAMLAB_RUNTIME_DIR` (the output of `scripts/fetch-web-test-runtime.sh`). The test generates a paper image and does not use user photos or add fixture binaries. It prepares the existing pack, then blocks uncached transport and tests the actual upload, crop, filter, compare, and save controls with mobile-sized viewports. These are Chromium emulation measurements, not physical Android or Safari performance claims.
