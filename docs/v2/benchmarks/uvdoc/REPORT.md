# Cam Lab UVDoc dewarping experiment (research only)

**Decision: do not ship or auto-apply UVDoc.** The official model usefully straightened a smooth synthetic Bengali-style page, but a valid ink mark close to the physical edge was mostly lost without OCR deterioration, foldovers, or out-of-bounds samples. This evaluation does not modify the app, bundle a model, or put user content into any external tool.

## Provenance and runtime

- Publisher-owned [PaddlePaddle/UVDoc ONNX release at exact revision `3bcf535371727d11e783101f79a504c68848aae3`](https://huggingface.co/PaddlePaddle/UVDoc_onnx/tree/3bcf535371727d11e783101f79a504c68848aae3); Apache-2.0 model-card label. `inference.onnx` is **31,684,150 bytes** and SHA-256 **`54cab30dc2cf347b4f3d6971c833b1c3d84f5ef17280f1f6d15796bff20e63d6`**, verified against its revision's LFS object. The graph has no external weights, opset 16, IR 8. No third-party conversion/checkpoint or published model Python code was executed.
- Original [UVDoc author MIT license](https://github.com/tanguymagne/UVDoc/blob/main/LICENSE), © 2023 Tanguy Magne, and [SIGGRAPH Asia paper](https://arxiv.org/abs/2302.02887). If a future package distributes this model, it should reconcile and retain the original MIT attribution alongside the publisher's packaging notice and record exact asset hashes; this experiment is not a license clearance.
- Input uses the [PaddleX BGR `[0,1]` reference](https://github.com/PaddlePaddle/PaddleX/blob/release/3.7/paddlex/inference/models/image_unwarping/predictor.py). Tests used ONNX Runtime CPU 1.21.1, 2 intra-op threads, existing Pillow/NumPy and local Tesseract Bengali+English. Downloaded official model plus four pinned binary wheels total **64,101,318 bytes**, under the 100 MiB cap. No Paddle/PyTorch install.
- On this cloud CPU, the final five-fixture run: **201 ms model session init, 220–282 ms inference per 720×960 image, 199.5 MiB process peak RSS** (Linux high-water mark for the unmodified model run, excluding independent OCR). Full output is **720×960**, not a low-resolution raster. The optional diagnostic run exporting the grid and independently resampling reached 347 MiB RSS; that is not a production overhead estimate. No phone benchmark or real issue of ink preservation has been certified by this sample.
- Cold-offline Chromium smoke also passed with the current ORT Web 1.19.2 single-thread WASM artifacts, no outbound or post-offline transport attempts. Model session initialized in 1.13 s; flat and smooth ran in 1.64 s and 1.66 s. Both 720×960 outputs differ from native by at most one discrete RGB channel value (mean absolute channel error ≤0.064); no browser DRAM claim.

## Results

All inputs are fabricated by `make_fixtures.py` with Bengali typesetting, dark ink and three colored rulings. Smooth and hard crease use known continuous synthetic displacement; crease does not model full self-overlapping 3D paper. The occluded fixture adds a dark polygon over text. Straightness uses RMS residual to a best-fit line at each colored ruling (three bands, pixels at 960px image height). OCR is character error rate (CER) versus the exact six scripted Bengali lines, over corresponding physical writing regions, with test ruler color masked **only for measurement**. Native exports are untouched.

| Fixture | Ruling residual before → after (px) | Matched OCR CER before → after | Writing/edge observation |
| --- | --- | --- | --- |
| Flat | 0 / 0 / 0 → 0.39 / 0.24 / 0.47 | 0% → 0% | No useful correction; the output crops/enlarges the sheet anyway, even though central writing survives. |
| Flat with in-page edge mark | 0 / 0 / 0 → 0.36 / 0.23 / 0.41 | 0% → 0% | Only **38.43%** of 432 edge-ink pixels are sampled; only **6.48%** inside a 12px safe output margin. This edge witness is not part of the OCR text. |
| Smooth curve | 14.27 / 15.13 / 16.13 → 1.32 / 3.51 / 5.57 | 13.19% → 2.08% | All measured dark writing samples covered with margin; ID and amount present after. |
| Hard crease | 17.68 / 18.72 / 19.99 → 4.98 / 8.60 / 6.52 | 52.78% → 23.61% | Still visibly uneven and high OCR error; both example numbers survive in this single result. |
| Occluded crease | 17.68 / 18.72 / 19.99 → 5.60 / 10.53 / 7.29 | 49.31% → 11.11% | Both hidden example number fields **remain absent**; all 7,759 mapped occlusion-core output pixels remain dark. Not restoration. |

The initial coarse rectangle sampled 92.48% dark pixels on the crease, **but that included dark backing outside the sheet**. The corrected analytic writing mask found 100% sampled inside the known writing ROI; this does not imply each glyph is equally readable, every real crease is safe, or the edge witness is harmless. The flat edge case is the measured content-loss counterexample.

### No synthesized ink, but loss remains possible

The official graph's final `GridSample` directly reads the source image tensor, using bilinear interpolation, align-corners coordinates and zero padding. We exposed only its existing grid as an additional output on a diagnostic copy, without modifying inference operations or weights. Its RGB output was exactly equal after 8-bit conversion. An independently written NumPy bilinear sampler matched each float output to within **1.37×10⁻⁷**. Dense-grid tests found zero nonpositive Jacobian cells and zero samples outside the source in all five inputs. The flat control nevertheless sampled source x ≈49–670 and y ≈48–918, so safe sampling does **not** establish full coverage of the photographed content.

## Candidate acceptance gate (not production-validated)

`measure.py` implements a **synthetic-only preflight**. On the known fixtures it permits the smooth candidate only:
1. Match the same three independent line traces (real implementation needs stable text baselines or visible rules, independent of the model and of assumed page shape). Require median pre-warp curvature ≥3 px at 960px height, ≥2px and ≥35% residual reduction, and **all** matched output residuals ≤6px. If no stable evidence, already flat, abrupt crease, large residual, or uncertainty: refuse. The numbers are prototype thresholds, not a general standard.
2. Separately require finite in-bounds, nonsingular sampling. Prove all significant source ink, edge components and nearby context have coverage with a safe output margin. The fixture gate requires ≥99.9% of known marked writing sampled ≥12px inside output and tests the edge component separately; the hard edge loss fails. In production a true document boundary, optional explicit user crop/protected regions, and stroke-component checks must precede any trial. Uncertain faint/colored marks or crop risk are refusal, not inferred background. Use multi-resolution and real receipts, margins, stamps, handwriting and Bengali book pages before setting safe thresholds.
3. Refuse known/uncertain occlusion and severe folds rather than suggesting recovery. Even when all checks pass, show a reversible, opt-in side-by-side preview; do not overwrite or rebind existing original/OCR. Re-OCR any accepted copy separately. Never claim restoration of hidden writing.

## Reproduce

This directory contains the synthetic fixture generator, exact truth text, and JSON results. Fixture images, rendered outputs, and grid arrays are generated locally rather than committed. Obtain the ONNX blob from the exact publisher revision above and verify the digest before use. Place it at `uvdoc.onnx`. Use Python 3.12 with NumPy, Pillow (RAQM), Noto Sans Bengali, `onnx==1.17.0`, `onnxruntime==1.21.1`, `protobuf==5.29.5`, `flatbuffers==25.2.10`, and the already-existing Cam Lab Bengali and English traineddata decompressed into `ben.traineddata` and `eng.traineddata`. Wheel and runtime digests are in `RUNTIME_SHA256SUMS`. No model binary or pickle is included.

Run `python3 make_fixtures.py`, `OMP_NUM_THREADS=2 OPENBLAS_NUM_THREADS=2 python3 run_uvdoc.py`, `OMP_NUM_THREADS=2 OPENBLAS_NUM_THREADS=2 python3 run_uvdoc.py --grid`, and `python3 measure.py`. Output includes small PNGs and JSON; diagnostic grid arrays are regenerated rather than distributed. Browser smoke scripts, where supported, reuse the app's existing ONNX Runtime Web files under `ort/`, use only `localhost` caching, and need `CHROME=/path/to/chromium node browser-probe.cjs` with `python3 -m http.server 48207 --bind 127.0.0.1` running locally. No browser success is needed for the no-ship conclusion.

### Portable Windows code path

A separate Linux x64 smoke ran the app-pinned ONNX Runtime 1.19.2 through portable C# code. It reproduced the four earlier 720×960 native exports byte-for-byte, took 242–297 ms per image (409 ms at 1080×1440), and used about 200 MiB peak RSS in a fresh single-run process with network sockets denied. Loading the C# session took 358 ms. This was not a native Windows GUI test; the matched-region OCR table above is the authoritative OCR measurement.
