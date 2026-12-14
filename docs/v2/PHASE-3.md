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

## Second slice: source-resolution one-image output

These paths process a new copy at the decoded original resolution, rather
than increasing the size of every editor page. They do not complete HD PDF,
batch HD storage, or all editor effects.

- **Web:** Tools → full-resolution PNG runs one JPEG/PNG through a cancellable
  local worker (25 MiB encoded, 12.5 MP, 8192 px maximum edge). Magic Color
  and Soft Paper are available. PNG output keeps alpha but is re-encoded.
  The offline download test opens 2620×1800 PNG and visually oriented
  1800×2620 JPEG input, checks output dimensions, color/ink marks, alpha,
  malformed input, and cancellation. Worker/OffscreenCanvas support is required.
  The existing document detail's “পেজের ছায়া কমান” also previews/downloads a
  separate PNG for the selected saved page instead of overwriting page one
  and losing faint ink. This latter tool keeps the *saved page's* dimensions,
  not unrecoverable source pixels. Both leave the library unchanged.
- **Windows:** Tools → original-resolution edit opens one local JPG/PNG
  (32 MiB encoded, 24 MP, 12000 px maximum edge) and saves a new PNG/JPG at
  its oriented dimensions. Includes Magic Color, Soft White, manual
  brightness/contrast, usable DPI, PNG transparency, or a JPEG white matte.
  The CI smoke test covers native save/reopen, source/vault preservation and
  rejection of invalid/oversized inputs. It does not replay the editor's
  crop, signature or annotation layers.
- **Android:** The scan editor can render a new source-resolution White
  Paper JPEG from a staged JPEG for an uncropped, unsplit and otherwise
  unedited page. For this workflow, disable Auto Crop before adding the image.
  It caps at 12.5 MP, 5000 pixels per side and a device-memory budget; it
  refuses unsupported pages rather than claiming to replay their edits.
  It normalizes EXIF orientation and does not pass through source metadata.
  The pure host path verifies a 2400×1800 edited JPEG, orientation matrices
  and original bytes; actual Android bitmap/picker and phone testing remain open.
