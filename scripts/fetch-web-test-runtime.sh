#!/usr/bin/env bash
# Get the same versioned binaries as sw.js, before running deterministic browser tests.
set -euo pipefail
out=${1:?usage: fetch-web-test-runtime.sh OUTPUT_DIRECTORY}
mkdir -p "$out"
out=$(cd "$out" && pwd)
work=$(mktemp -d "$out/.camlab-web-fixtures.XXXXXX")
trap 'rm -rf "$work"' EXIT
while read -r digest name url; do
  if [[ -f "$out/$name" ]] && printf '%s  %s\n' "$digest" "$out/$name" | sha256sum --status -c -; then
    continue
  fi
  echo "Fetching pinned browser test asset: $name"
  curl --fail --silent --show-error --location --retry 3 --connect-timeout 15 --max-time 40 "$url" -o "$work/$name"
  printf '%s  %s\n' "$digest" "$work/$name" | sha256sum -c -
  mv "$work/$name" "$out/$name"
done <<'ASSETS'
98ccf17aa10c20bb1301762618fcc9b6ab3a4e7f26b6071d64d0b41154df3875 jspdf.umd.min.js https://cdnjs.cloudflare.com/ajax/libs/jspdf/2.5.1/jspdf.umd.min.js
a8e29918d098b2b06e1012bdaeffb4aec0445c5d5654709023e0bd1f442a80e8 tesseract.min.js https://cdn.jsdelivr.net/npm/tesseract.js@5.1.1/dist/tesseract.min.js
aca1229639fc9907d86f96e825955a2b7c5716d17f3bc3acd71f9c7ab66181fc worker.min.js https://cdn.jsdelivr.net/npm/tesseract.js@5.1.1/dist/worker.min.js
8f04aa0cc81e7bde33f80e92fa01a7a665f0b4884d098acf5de9c7104a11dfaa tesseract-core-lstm.wasm.js https://cdn.jsdelivr.net/npm/tesseract.js-core@5.1.1/tesseract-core-lstm.wasm.js
a7c1fd170b796d6b8d01b401d4bfcc54409f47b313a200e9e3756ce20d742725 ben.traineddata.gz https://cdn.jsdelivr.net/npm/@tesseract.js-data/ben/4.0.0_best_int/ben.traineddata.gz
45b4cb346724ac1774f1c36f42f182b887bcdb28ebe63e6fff90ac41f3fcff91 eng.traineddata.gz https://cdn.jsdelivr.net/npm/@tesseract.js-data/eng/4.0.0_best_int/eng.traineddata.gz
6c5e8696a7993c8af6bbf7666a8acf7f3179165939d9dba459506a59c178061a ort.min.js https://cdn.jsdelivr.net/npm/onnxruntime-web@1.19.2/dist/ort.min.js
d870a377322c3053fb97432d548423f165dd15e2af232947592fc07b0d2f3639 ort-wasm-simd-threaded.mjs https://cdn.jsdelivr.net/npm/onnxruntime-web@1.19.2/dist/ort-wasm-simd-threaded.mjs
1bf0b9ed7ad025cf9ca88ce6da29e54df3f128a169f8241d71823e81f078d578 ort-wasm-simd-threaded.wasm https://cdn.jsdelivr.net/npm/onnxruntime-web@1.19.2/dist/ort-wasm-simd-threaded.wasm
ASSETS
