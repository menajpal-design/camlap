# Android native PDF rotation: host proof and unactivated NDK plan

**Status:** host experiment only at Cam Lab source baseline
`6399d0afc13db52374ee2b57c31baf55d68b807b`. This directory adds no Android
dependencies, downloads, native libraries, UI controls, workflow, or release
artifacts. Android native editing remains unimplemented. A synthetic marker
tests refusal policy, not digital-signature validity.

## Host reproduction

On glibc Linux x86-64 with CPython 3.12, from the project root:

```sh
python3.12 -m venv /tmp/camlab-qpdf-host
/tmp/camlab-qpdf-host/bin/python -m pip install --only-binary=:all: --require-hashes \
  -r docs/v2/android-pdf-qpdf/requirements-linux-x64-py312.txt
/tmp/camlab-qpdf-host/bin/python docs/v2/android-pdf-qpdf/verify_rotation.py
```

Make the install separately if the test needs to run disconnected. The six
exact host wheel hashes are locked; their Python/ABI/platform selection is
intentional. A fresh virtual environment also passed with only predownloaded
wheels and `pip --no-index --require-hashes`. The fixture script creates all
specimens in memory; it needs no real documents, network, pdfbox, phone, or
Android SDK. `pikepdf 10.18.4` runs qpdf **12.4.2**; this wheel is only
a host harness, not an Android dependency or a suggested shipping version.

- Harness SHA-256: `05818dc119777bc2e887d721e27152f82553aaab1dcefd81f544afc90a15a999`.
- Requirements SHA-256: `9ba60b7908b398bcd6ef7b9ebb99b68ccf405408afab7f148c2015c209593ffa`.
- The pikepdf wheel is 2,741,919 bytes; its Linux x64 qpdf shared object is
  4,998,217 bytes. These are **not** Android APK or ABI sizes.
- Starting rotations are `[90, 90, 180]`, with the first two inherited from
  a page-tree node. Rotating only page 2 yields `[90, 180, 180]` clockwise
  and `[90, 0, 180]` counterclockwise.
- Independent PyMuPDF checks confirm exact extracted text and existing note.
  Independent pypdf checks confirm identical decoded content streams and physical
  MediaBoxes, with SHA-256 proving original bytes unchanged.
- Ten guard fixtures are refused: two encrypted documents (one with empty user
  password), AcroForm, permissions marker, nested synthetic signature
  dictionary, widget, JavaScript, bad xref, truncation and oversized input.
  A fixture-generation warning about the intentionally orphaned widget is
  expected. It is not evidence of a parser warning accepted during editing.
- Bounds cover host input size, post-parse page/object traversal, and post-save
  output validation. They do **not** bound the parser's transient memory or
  elapsed time. No fuzzing, Android device execution, JNI, or real signed file
  verification is implied.

## Backend decision

- [Android PdfRenderer](https://developer.android.com/reference/android/graphics/pdf/PdfRenderer)
  can write the current supported PDF state on newer APIs. Its
  [Page API](https://developer.android.com/reference/android/graphics/pdf/PdfRenderer.Page)
  provides an affine *bitmap rendering* transform and form edits, not page
  dictionary rotation. Android PDF Tools currently imports bitmaps; exporting
  that route cannot preserve the original text layer.
- Android PDFBox 2.0.27.0 has a usable setRotation API, but is not approved
  for packaging (outdated port, unresolved provenance/security on forks).
  The app's existing pdf-lib JavaScript is not a maintained Android native
  parser; Windows PDFsharp is not an Android backend.
- [MuPDF Android](https://mupdf.readthedocs.io/en/latest/guide/using-with-android.html)
  is real JNI and maintained, but its AGPL/commercial terms require a separate
  approved licensing decision. No SDK is included here.
- [Official qpdf](https://github.com/qpdf/qpdf) is Apache-2.0, actively
  maintained, with [relative native rotation](https://qpdf.readthedocs.io/en/stable/cli.html).
  A current build should start at **12.4.3**, not the host wheel's 12.4.2:
  see [release notes](https://qpdf.readthedocs.io/en/stable/release-notes.html)
  for security/parser fixes. Its public headers expose
  [QPDF::setAttemptRecovery / setMaxWarnings](https://github.com/qpdf/qpdf/blob/v12.4.3/include/qpdf/QPDF.hh)
  and [QPDFPageObjectHelper::rotatePage](https://github.com/qpdf/qpdf/blob/v12.4.3/include/qpdf/QPDFPageObjectHelper.hh).
  License/NOTICE obligations and transitive native components still need review.

## Throwaway GitHub-hosted ABI proof (plan only)

Feasible as a standalone manually triggered job or a one-use repo, with **no**
app dependency, publishing permissions, artifacts promoted to releases, real
documents, signing keys, or model downloads. Use `ubuntu-24.04` with two matrix
jobs for `arm64-v8a` and `x86_64`, a read-only token, and a 25-minute per-job
budget. A Linux hosted runner can compile either ABI; compiling arm64 on x64
does not execute it. GitHub's [runner specification](https://docs.github.com/en/actions/reference/runners/github-hosted-runners)
lists 4 vCPU/16 GB RAM/14 GB storage for standard public Linux x64 runners
(private standard runners have fewer CPUs/RAM). The
[Ubuntu image inventory](https://github.com/actions/runner-images/blob/main/images/ubuntu/Ubuntu2404-Readme.md)
listed NDK `29.0.14206865`, CMake and Ninja during this audit; verify
`source.properties`, CMake and Ninja in the job rather than using a moving
`ANDROID_NDK_LATEST_HOME`. If absent, install exactly
`sdkmanager "ndk;29.0.14206865"` or fail clearly. API 24 matches the app's
minimum. NDK r29 includes the
[16 KiB ELF defaults](https://developer.android.com/guide/practices/page-sizes);
still verify the finished ELF and all its dependencies.

### Reproducible inputs

| Component | Official source and pin | Bytes; SHA-256 |
| --- | --- | --- |
| qpdf | [v12.4.3 release](https://github.com/qpdf/qpdf/releases/tag/v12.4.3), peeled tag commit `ef1d5e746fff340928cbc8ee4dffe82074abbbc7`; [release tarball](https://github.com/qpdf/qpdf/releases/download/v12.4.3/qpdf-12.4.3.tar.gz) | 19,734,871; `c65364f01a47bdbbe3347288fcb47974138192b780827ef815fc677429733563` |
| libjpeg-turbo | [3.2.1 release](https://github.com/libjpeg-turbo/libjpeg-turbo/releases/tag/3.2.1); [release tarball](https://github.com/libjpeg-turbo/libjpeg-turbo/releases/download/3.2.1/libjpeg-turbo-3.2.1.tar.gz) | 2,549,854; `c27ad72a68da151177929aa969ae773a2da5ac2af9ce946079314fdac8cece7f` |
| zlib | NDK's Android sysroot zlib headers and Android `libz` | No separate host zlib or binary tarball |
| NDK | [Android NDK/CMake guide](https://developer.android.com/ndk/guides/cmake), official side-by-side SDK package `29.0.14206865` | Not downloaded or measured in this audit |

The release API reports both tarball digests; for actual supply-chain gate
check qpdf's published checksum/signature with the authenticated maintainer
key or Sigstore identity and retain upstream license/notice files (including
libjpeg-turbo's own IJG/BSD/zlib notices) in any future package.

### Steps and acceptance

1. Log toolchain revisions and `df -h`; verify archive sizes/SHA-256 *before*
   extraction. If using repo/action checkout, pin third-party/action refs to
   full reviewed commits. Use runner temp, no persistent cache, `Release`
   builds and at most two simultaneous compiler jobs per matrix worker.
2. For each ABI, configure libjpeg-turbo against
   `$ANDROID_HOME/ndk/29.0.14206865/build/cmake/android.toolchain.cmake`,
   `-DANDROID_ABI=<abi> -DANDROID_PLATFORM=android-24`. Use PIC static
   `libjpeg.a`, per-ABI install prefix with `lib` directory, and initially
   disable SIMD to avoid cross-assembler dependencies in this size/symbol
   probe. Do not link runner Linux JPEG/zlib.
3. Configure qpdf using the same toolchain, ABI and platform; set
   `BUILD_DOC=OFF`, `BUILD_SHARED_LIBS=OFF`, `BUILD_STATIC_LIBS=ON`,
   `CMAKE_POSITION_INDEPENDENT_CODE=ON`, `USE_IMPLICIT_CRYPTO=OFF`,
   `ALLOW_CRYPTO_NATIVE=ON`, `REQUIRE_CRYPTO_NATIVE=ON`, `STATIC_JPEG=ON`,
   `CMAKE_DISABLE_FIND_PACKAGE_PkgConfig=TRUE` and explicit target
   `LIBJPEG_LIB_PATH` / `LIBJPEG_H_PATH`. Inspect the
   [official qpdf build guide](https://qpdf.readthedocs.io/en/stable/installation.html)
   and [pinned CMake dependencies](https://github.com/qpdf/qpdf/blob/v12.4.3/libqpdf/CMakeLists.txt);
   if cross configuration discovers a host library, stop rather than suppressing
   the check. Build the library target only. Link it into a minimal test
   shared object with one JNI smoke entry point using the intended Android
   libc++ policy; avoid deploying a second incompatible `libc++_shared.so`.
4. Record elapsed time, peak disk delta and exact `wc -c`/SHA-256 per ABI.
   Check architecture, program headers/load alignment (16 KiB), dynamic
   dependencies and the exported JNI symbol with NDK `llvm-readelf`/tools.
   Require Android-target paths/ELF with no host glibc dependency. Do not put
   binaries in Git. The sources above total 21.3 MiB compressed; plan for
   2–4 GiB temporary space and 5–15 minutes per ABI with preinstalled NDK,
   **estimates**, not measurements. A missing NDK/emulator installation is
   additional disk/time: log/free-space gate first.
5. Separate optional x86_64 Android-emulator task: load a minimal test APK and
   run the same native operation with networking disabled. Reuse a pre-equipped
   runner/emulator if present; do not imply an ELF inspection validates JNI
   loading. arm64 still needs real Android hardware or an appropriate
   arm64 execution environment; an x86 emulator cannot verify it.

A compile gate is not a feature release gate. Production design should stream
a bounded input into private storage, keep source and output descriptors
separate, reject encrypted (including an empty password), signed, interactive,
active, malformed and oversized files before writing; disable recovery and
reject warnings. Protect parsing itself in a nonexported isolated worker
with time/cancellation and resource limits, not just a post-parse object count.
Write to a bounded scratch output, validate/independently re-open it, and only
then expose a new SAF save; discard partial output and never write the source.
Test document text, page-tree inherited rotations, signed/encrypted markers
plus real unmodified signature fixtures, interactive forms, existing annotations
and fault behavior on Android independently before showing a native editor.

Follow-up [API 35 x86_64 isolated service diagnostic](https://github.com/menajpal-design/camlap/actions/runs/49391833146) verified ±90° with protected-document refusals and independent output checks. This was a standalone diagnostic with no app linkage. See [parser/resource and safe-save readiness](../../../scripts/qpdf-release-readiness/README.md) before considering production activation.
