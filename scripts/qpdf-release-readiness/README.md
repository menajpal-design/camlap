# Android native PDF rotation: release-readiness review (not activated)

Source review baseline: `32d45f068ca8a0c115fea630e1cc526347e57ec7`.
This directory contains optional source-only experiments **outside all app
source sets**. It adds no JNI binaries, build configuration, permissions,
providers, services, feature flags, or user-facing action to Cam Lab.

## Decision and evidence

**Do not enable arbitrary-document native rotation yet.** The [isolated
API 35 hosted diagnostic](https://github.com/menajpal-design/camlap/actions/runs/49391833146)
proved qpdf can rotate a selected PDF page inside a separate Android UID when
fed trusted synthetic descriptor-backed PDFs; independent readers proved
retained text, content and page geometry, and unsafe fixture classes were
refused. The [earlier ABI check](https://github.com/menajpal-design/camlap/actions/runs/49388202689)
proved arm64-v8a and x86_64 marker cross-linking, not arbitrary file parsing,
32-bit ARM, API 24 execution, a full Cam Lab package or update. The actual-app
offline start/editor smoke is a separate gate, not PDF-native proof.
Web/Windows availability does not change the Android support claim.

This review found a practical improvement over the trusted-fixture harness:
the [qpdf 12.4.3 C API](https://github.com/qpdf/qpdf/blob/v12.4.3/include/qpdf/qpdf-c.h)
exposes process-global parser/container/filter/decoder limits. The
[enum definitions](https://github.com/qpdf/qpdf/blob/v12.4.3/include/qpdf/Constants.h)
and [implementations](https://github.com/qpdf/qpdf/blob/v12.4.3/libqpdf/global.cc)
are version-specific. `WorkerLimits.cc` uses the public setters and verifies
every value by readback with **only the exact qpdf version**. These settings
are static for all parses in the process and must be configured before parsing,
never from a shared or production app process. A 4 MiB Flate decoded-output
limit was exercised against valid synthetic zlib data at and above the ceiling.
An actual host qpdf 12.4.3 build with this profile also passed the previously
reviewed trusted ±90° fixtures, both identity/descriptor refusals and all
eight document refusals. Not a parser stress/fuzzing or Android resource test.

A 2 MiB compressed input limit does **not** bound decompressed streams or xref
allocation; per-decoder caps are not aggregate decoded bytes, RSS, or elapsed
time. Object and page checks performed after parsing do not defend the parser
itself. Android's SDK has no portable per-service hard RSS cap via a normal
manifest entry. A watchdog and isolated UID contain scope and duration, but
can still leave memory pressure before the watchdog executes. Do not add a
hand-written partial PDF parser or lexical signature screening to claim a
secure result. Limit profile + conservative decoding + bounded broker + new
device fault/compatibility evidence are the practical next gate.

## V0 scope and end-to-end flow

Only rotate **one selected page ±90°** and create a distinct PDF copy.
Accept a single locally selected existing PDF through the system picker. No
cloud fetching, permission requests for all files, networking, OCR, content
rewriting, rasterization, preview parsing in the UI process, annotations or
forms editing. No silent fallback to bitmap export. Without a supported
worker/build leave the native-edit action hidden, not a nonfunctional button.

1. **Source capture / no write grant.** Require explicit local source selection
   (`ACTION_OPEN_DOCUMENT` PDF with `EXTRA_LOCAL_ONLY`; this extra is a hint,
   not a defense against a provider). Initially allow only a tested local system
   provider and fail closed on unidentified providers, remote URIs, links,
   streams that do not complete, and size/type mismatches. Do not request
   persisted grants, load a PDF during Home launch, or accept share intents.
   An IO worker privately stages the provider's byte stream into a fresh
   job-only cache directory, reading through at most 2 MiB + 1 byte so
   unverified metadata cannot bypass the cap. `RotationInput` demonstrates
   that byte ceiling, source SHA, early header rejection and cleanup on
   oversize, cancellation and provider close failure; the header is a format
   hint, not document validation. Provider-returned bytes contain no trusted
   paths. If `read()` hangs, a predicate cannot interrupt it; live Android
   integration must use cancelable/closable provider open on a separately
   bounded executor, one concurrent admission, and suppress late callbacks.
2. **Separate one-shot worker.** A service using
   [`android:isolatedProcess=true`](https://developer.android.com/guide/topics/manifest/service-element#isolated)
   and `exported=false`, bound explicitly by the same app, receives only an
   exact command/op ID, a read-only regular staged descriptor, and a distinct,
   write-only, empty regular output descriptor; no external URIs, root paths,
   network permissions or arbitrary Binder operations. Validate types,
   `F_GETFL`, input length, empty output, inode/device inequality and command
   values worker-side before allocating. Do not share new privileges with
   the UI process. Only one request per worker; no auto-retry of malformed or
   timed-out input. Authenticate message/callback origin at the service
   boundary, close both FD copies on every path, and terminate/recreate the
   process for any protocol/native failure, cancellation or completed job.
   The broker uses a generation ID and deadline, a dedicated staging admission
   gate, Binder death, and discard-on-timeout. The worker must start an 8s
   process-kill watchdog on a different thread **before** qpdf/JNI work and
   never turn a timed-out or stale response into success.
3. **Parse/write conservatively.** Set limits before reading, disable recovery
   and fail on **every** parser or writer warning (warning cap is not warning
   suppression). Base targets: input 2 MiB, output 4 MiB with hard sink limit
   before writes; 16 pages; at most 10,000 indirect objects and 50,000 direct
   graph visits; depth 48; standard 90°-multiple rotation/finite positive page
   boxes only; per-container 2,048 and filter chain 4. Proposed decoder caps
   are in `WorkerLimits.cc`. No stream content rewriting: preserve streams,
   do not request image or content extraction/decoding merely for preview.
   Reject encrypted files even if they decrypt using an empty password, and
   never prompt for password. Reject signatures/timestamps/DocMDP and their
   dictionary markers (including nested and indirect references), AcroForm,
   XFA, link/actions/JavaScript/launch/attachments/embedded files, media and
   portfolios. For V0 exclude all annotation subtypes except a vetted passive
   text note; an uncertain case must not become a successful export. Limit
   graph scan without following each indirect object repeatedly, but don't
   substitute it for parser limits. A new output must be validated in the
   isolated worker (or a separately budgeted fresh worker) after close:
   expected page count, relative selected rotation, untouched other page
   geometry and absence of skipped/refused structural features. The binary
   edit never overwrites input and never exports partially written scratch.
4. **Manual save, separate copy.** Show original name and selected page, and
   present an explicit `Save rotated copy` only after worker output validation.
   Keep a fully verified private output until the person decides; original
   staging and output have short expiry/only one active job, and all leftovers
   are swept on cancellation, Binder death and restart. No automatic external
   write. Android documents
   [`ACTION_CREATE_DOCUMENT` as creating a new file](https://developer.android.com/training/data-storage/shared/documents-files#save-file)
   rather than replacing an existing one (same names become numbered).
   Still accept only verified local provider/new-file semantics, compare URI
   identity and document ID (both authorities plus exact IDs), and open in
   nontruncating mode `rw`. Compare output descriptor type, initial length
   0 and dev/inode to any source/native descriptors before any bytes are
   written. Reject providers with unknown identity, virtual/piped FDs, alias,
   existing contents, or inability to prove distinct identity. Do not open an
   unverified provider destination in `w`, `wt` or `rwt` to find out: it may
   already have truncated an alias. Recheck output fingerprint and successful
   close before reporting saved; never delete or truncate a user-selected
   existing file as recovery. If provider-specific non-overwrite behavior
   cannot be proved, restrict the first test to app-private generated copies
   and explicit share, with no SAF write capability shipped. Do not retain
   raw URIs, owner names, paths, document content, native errors containing
   file details, or crash dumps in production logs.

## Build, notice and test gates

- **Pin and maintain:** use official qpdf 12.4.3 and libjpeg-turbo 3.2.1
  source digests from the [ABI SOP](../../docs/v2/android-pdf-qpdf/README.md),
  exact SDK NDK r29 build and sysroot zlib, reproducible toolchain settings,
  signed provenance/known maintainers, source review, SBOM and update
  owner/checklist. Record actual target ELF hashes, DT_NEEDED/link flags,
  licenses and notices for qpdf Apache-2.0, JPEG IJG/BSD/zlib components,
  NDK/C++ runtime and any optional transitive components. Avoid unsupported
  PDFBox ports, unapproved MuPDF licenses and extra network libraries.
  Re-audit qpdf hardening and rerun malformed-refusal and profile regressions
  on every upgrade; refuse unknown binary/version, no downloadable parser.
- **Do not change the current APK:** app declares AGP 8.2.2, compile/target
  SDK 34, minimum 24, and arm64-v8a + armeabi-v7a. Diagnostic x86_64 is not a
  release ABI or proof of ARM behavior. To keep old installs working, leave
  current package and signing keys unchanged, either build/test each support
  ABI or explicitly hide the optional feature on unverified ABIs (including
  armeabi-v7a). Never trigger native library loading on app start; missing ABI
  remains a supported manual workflow without loss of normal functions.
  [16 KiB Android guidance](https://developer.android.com/guide/practices/page-sizes)
  distinguishes NDK ELF and APK ZIP alignment. Check every `PT_LOAD` and all
  transitive .so files, SONAME and exports, plus final APK/AAB alignment and
  extraction/install behavior with `zipalign -c -P 16 -v 4`. AGP 8.2.2 is older
  than the documented >=8.5.1 recommendation: do not flip default packaging
  here; measure and separately review any AGP/packaging change and a true
  16 KiB ARM64 device. Compare real APK per ABI, installed size, load time,
  native memory and old-API behavior rather than using desktop wheel sizes.
- **Next smallest step:** re-run the isolated diagnostic with this limit
  profile on API35 x86_64 and a supported arm64 device (API24 and a 16 KiB
  modern device as available). Measure NDK/library and APK deltas and peak
  worker RSS after each fixture; add controlled positive cases with real
  page-tree inheritance, nonzero MediaBoxes, Bengali/English text/photo
  scans, notes and metadata; use doc-free generated cases and the already
  approved synthetic refusal cases (no arbitrary exploit fixtures). Measure
  8s timeout via injected long-wait/no-op at the worker seam, binder kill,
  storage exhaustion, stale result, cancellation, failed close and general
  error classifications; verify input bytes and prior library unchanged,
  empty/cleaned outputs. Tiny positive files should normally finish
  comfortably below the deadline; measure sustained runs and attest the UI
  remains responsive and app process survives service kills on a low-memory
  device. Gate any ADR proposing limits or bulk behavior on actual metrics.
  Until then, no package or production feature activation.
- **Future supervised app-only trial:** after worker gates, install a diagnostic
  lab build from the verified Cam Lab APK in a disposable environment, prove
  no release-signature drift, source URI read-only and destination alias refusal
  on supported local providers, independent text/page state from saved output,
  import/edit unaffected and no raw-document logs. Separate optional Android
  production review, privacy and dependency review and user-facing copy from the
  technical emulator harness.

## Local prototypes (no Android dependencies)

```sh
p=scripts/qpdf-release-readiness
t=$(mktemp -d)
javac --release 8 -d "$t" "$p"/RotationInput*.java
java -cp "$t" RotationInputSmoke

# Use the official SHA-verified host CMake builds of qpdf 12.4.3 + libjpeg-turbo 3.2.1.
c++ -std=c++20 -Wall -Wextra -Werror \
  -I "$QPDF_SRC/include" -I "$QPDF_BUILD/include" \
  "$p/WorkerLimits.cc" "$p/WorkerLimitsSmoke.cc" \
  "$QPDF_BUILD/libqpdf/libqpdf.a" "$JPEG_BUILD/libjpeg.a" -lz -pthread -o "$t/profile"
"$t/profile"
rm -r "$t"
```

These exercises prove source staging checks and the chosen qpdf API/decoder
limit on a host. Nothing in this directory accesses Android URIs, opens a
destination, binds a service, runs on a handset, or establishes a total
process memory cap.
