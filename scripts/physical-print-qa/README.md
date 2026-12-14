# Physical printer qualification (QA only)

This one-page control contains synthetic rectangles, reference lengths and no
photos or records. Generate it without an app build or network access:

```sh
python3 scripts/physical-print-qa/calibration.py calibration.pdf
# Optional independent digital check (PyMuPDF 1.26.6, isolated QA environment):
python3 scripts/physical-print-qa/check.py calibration.pdf
```

The PDF reader hint discourages scaling but cannot override driver settings.

1. Set physical **A4, landscape, Actual size / 100%**, one page per sheet.
   Disable Fit/Shrink, borderless expansion, and any printer scaling.
2. Print the control. Measure at line centers with a millimeter ruler: the
   200 mm horizontal and 100 mm vertical ticks, four upright 37.592 × 50.292 mm
   outlines, all three 5 mm gaps, and both 85.60 × 53.98 mm ID-1 boxes. Check
   that the four corner marks appeared. If a ±0.5 mm QA tolerance is missed
   or a corner clips, record the actual result, do not pass or silently scale.
3. Print an **app-exported sheet** separately. The control passing does not
   qualify the app. Use a synthetic high-contrast portrait with a visible
   edge. Export the 1.48 × 1.98 in four-across preset. Set 5 mm spacing where
   supported, otherwise record the computed gap shown by the platform. Measure
   each portrait and all three gaps against those settings. Record clipped
   cut marks, orientation, and errors. Export and measure synthetic ID-1
   front/back separately. Also check preview-to-export and Last Size across
   restart, and test app-native Print independently of printing the PDF.
4. Record platform/commit, printer/driver, reader/version, paper/driver
   settings, measurements, and pass/fail for each sheet and print route.
   Do not send a real portrait or ID to QA.

The ±0.5 mm threshold is an internal QA target, not an authority's photo
requirement. This repository records a digitally verified control, **not a
physical passing print**.
