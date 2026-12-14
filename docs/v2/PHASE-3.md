# Phase 3 — whitening and encoded originals, first slice

Status: a verified subset of the quality pipeline, not full Phase 3 or
V2.0 completion. No production release from this branch.

## Web Magic Color and Soft Paper

Replace global lightening on the Magic Color path with a local illumination
estimate and cautious paper/mark separation. Brightness and contrast remain
manual controls. The alternate Soft Paper profile keeps more tonal range;
the existing Lighten mode is unchanged. The output dimensions and alpha
are retained, and the original is not modified. The versioned offline shell
includes the filter algorithm.

On the synthetic 1100×850 hard-shadow page, the darkest paper channel at the
shadow seam moved from 140/255 to 255/255; the sampled faint pencil from
255/255 (erased) to at most 207/255. At 2200×1700 the pencil sample was at most
202/255 and dimensions were unchanged. The test checks Bengali/English
marks, red/blue stamps, opacity, original mode and actual editor controls.
Those fixture numbers are not measurements on a user's documents.

## Windows Magic Color and Soft White

Magic Color and Soft White apply the estimate to full-size rows of the
already decoded image, keeping manual controls and the previous ID-photo
color treatment. The math tests exercise gradient/hard shadows, faint
marks, colored stamps, alpha, source non-mutation, and manual adjustments.
On a Windows runner the same smoke test exercises the actual GDI+ adapter
and PNG save/reopen. The existing source import limit is not changed.

## Android original image file (separate from edited export)

A new scan or gallery import can retain encoded originals in app-private
cache during the current editor session, with 32 MiB per source and 192 MiB
per session. “মূল ছবি হুবহু সংরক্ষণ” exports the original file unmodified
and warns that embedded metadata, including location when present, is
retained. If staging exceeds the limits or is unavailable, the normal
edited import still works when the input is supported; no source-export
option appears for that page. Phone/device picker testing remains open.
The host test verifies an encoded 1605×903 fixture byte-for-byte and
checks staging limits, cancellation, and truncated export handling.

This does not keep persistent originals after closing the editor or
upgrade old documents; edited previews and PDF/JPG output still use the
earlier resolution limits. Do not label these outputs full-resolution.

## Reproduce and remaining work

- Web: run `node js/tests/document-whitening.cjs` with the same local
  Playwright setup as the offline suite.
- Windows: `dotnet run --project desktop/tests/whitening/WhiteningSmoke.csproj --configuration Release`.
- Android: `sh android/tests/host/test-encoded-scan-staging.sh` with Java 17,
  plus the APK build and signature verification.
- Still required: original-backed full-resolution **edited** exports and
  reopen/migration; heterogeneous real paper and camera/print tests; reliable
  finger segmentation/correction and conservative treatment of occluded
  text. No hallucinated text or generative identity changes.
