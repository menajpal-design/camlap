# Optional real-camera boundary benchmark

This measures the actual Web live neural detection method against annotated
frames from real camera footage. It complements the synthetic assertions
in `js/tests/live-document-boundary.cjs`; it does not substitute for the
device scan/auto-capture review.

## Dataset and attribution

The reproducible sample comes from [SmartDoc Challenge 1 v1.0.0](https://doi.org/10.5281/zenodo.1230218),
released under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).
Please cite: Jean-Christophe Burie, Joseph Chazalon, Mickaël Coustaty,
Sébastien Eskenazi, Muhammad Muzzamil Luqman, Maroua Mehri, Nibal Nayef,
Jean-Marc Ogier, Sophea Prum, and Marçal Rusiñol, *ICDAR2015 Competition
on Smartphone Document Capture and OCR (SmartDoc)*,
[ICDAR 2015](https://doi.org/10.1109/ICDAR.2015.7333943).
Original videos and images are not redistributed in this repository.
The helper decodes selected frames to unscaled PNG; it preserves coordinates
from the annotations. Select six evenly spaced frames from each of the
three sample clips before evaluating: datasheet, letter, and magazine. All
are 1920×1080, have a visible page, and share the same backdrop category.

## Reproduce

Requires Python 3.11+, ffmpeg, and the normal Playwright/Chromium browser
test dependencies. Download the sample, not the 1.5 GB full dataset:

```sh
work=$(mktemp -d)
curl --fail --location --retry 2 \
  'https://zenodo.org/records/1230218/files/sampleDataset.tar.gz' \
  -o "$work/sampleDataset.tar.gz"
python3 scripts/prepare-smartdoc-fixtures.py "$work/sampleDataset.tar.gz" "$work/frames"
bash scripts/fetch-web-test-runtime.sh "$work/runtime"
python3 -m http.server 48121 --bind 127.0.0.1 &
server=$!
trap 'kill "$server" 2>/dev/null || true' EXIT
export CAMLAB_SMARTDOC_FIXTURES="$work/frames" CAMLAB_RUNTIME_DIR="$work/runtime"
node js/tests/benchmark-smartdoc.cjs
git show aced3d05ce7217f048b826c74395712040402f27:js/ai_doc_detector.js > "$work/pre-edge-detector.js"
CAMLAB_BASELINE_DETECTOR="$work/pre-edge-detector.js" node js/tests/benchmark-smartdoc.cjs
```

All browser resources are local or intercepted from pinned local fixtures;
the benchmark blocks unrelated external requests. Report the share of
annotated frames detected, the largest per-frame corner error as a percent
of image diagonal, and median/p90 inference times. There is no new release
gate based on this deliberately small sample.

## Initial comparison

Chromium headless CPU/WASM; measured one run per revision in the same
environment, excluding image decoding and browser/model startup. Wall times
are exploratory and do not establish a minimum device frame rate.

| Web detector revision | Detected | All corners within 5% | Median max corner error | p90 max corner error | Median / p90 ms |
| --- | ---: | ---: | ---: | ---: | ---: |
| `aced3d0` Web baseline | 18/18 | 18/18 | 0.500% | 1.578% | 169 / 191 |
| `53b99ae` offline/corner slice | 18/18 | 18/18 | 0.429% | 1.683% | 151 / 205 |

Both revisions selected FastViT-T8 on all frames. The newer version improved
the median here, but the p90 error and p90 time were higher; the sample
does not show a uniform improvement. There are no negative frames, occlusion
claims, camera-permission checks, or Android/Windows performance results.
The synthetic perspective regression exercises the PointAI correction path,
which did not activate on these three clips.
