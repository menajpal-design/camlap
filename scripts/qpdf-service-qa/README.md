# Standalone Android qpdf service diagnostic (unshipped)

This folder is a diagnostic project only. Cam Lab does not reference it, and
there is no publishing workflow, launcher, document picker or INTERNET
permission. It accepts only byte-matched synthetic PDFs generated below, not
user documents. No generated APK, PDF, JNI library or toolchain is checked in.

## Evidence and scope

On x86-64 Linux, the exact diagnostic C++ descriptor core compiled with
GCC C++20 `-Wall -Wextra -Werror`, official qpdf **12.4.3**
(`c65364f01a47bdbbe3347288fcb47974138192b780827ef815fc677429733563` tar SHA),
libjpeg-turbo **3.2.1** (release SHA pinned in the build script), and host zlib.
Both rotations passed independent PyMuPDF and pypdf checks: extracted text,
decoded content streams, original MediaBoxes, existing note, inherited
rotation and unaffected pages were preserved. Source SHA remained unchanged.
Eight document refusals (both encrypted variants, permissions/signature marker,
AcroForm, widget, JS marker, malformed xref) and two descriptor refusals
(same inode and writable input) passed. The fixtures contain no private data or
valid signatures. Two independent runs of fixture generation produced
identical PDF bytes.

The standalone Java/manifest debug APK also built and passed signature/permission
inspection locally **without JNI present**. It cannot pass the runtime
instrumentation in that state. Prior GitHub diagnostic run
[49388202689](https://github.com/menajpal-design/camlap/actions/runs/49388202689)
at `60d36cee9478630c5e498f40d7bcdcbfe4ab209f` proved qpdf cross-linking for
both ABIs with a version marker, not JNI calls, binder behavior, or parsing.
The new native Android build, isolated service and Android runtime are
**not verified yet**. A successful x86_64 emulator check does not prove arm64
hardware behavior or real PDF compatibility.

## Build and run on a disposable Linux runner

Use a disposable runner/emulator only. Allow at most 25 minutes per job,
preinstall the official exact NDK **29.0.14206865**, CMake/Ninja and JDK 17,
Android platform 34 for the standalone APK, Gradle **8.7** and the pinned AGP
**8.2.2** in this project. Follow the repository's
[SHA-verified qpdf ABI SOP](../../docs/v2/android-pdf-qpdf/README.md);
`build-android-native.sh` repeats the verified source-download and target
flags from the successful ABI job but links this diagnostic JNI entry point.
Log the exact emulator, SDK and system image revisions from SDK Manager.
If /dev/kvm is missing, inaccessible, or the official emulator reports
acceleration unavailable, fail rather than attempting slow software fallback.
Allow at least 3 GiB free for native builds, plus additional free disk for the
Android API 35 system image and disposable AVD.

From the repo root (native line requires the NDK, not only build-tools):

```sh
qa=scripts/qpdf-service-qa
python3.12 -m venv /tmp/camlab-qpdf-instrument
export QPDF_QA_PYTHON=/tmp/camlab-qpdf-instrument/bin/python
"$QPDF_QA_PYTHON" -m pip install --only-binary=:all: --require-hashes \
  -r docs/v2/android-pdf-qpdf/requirements-linux-x64-py312.txt
"$QPDF_QA_PYTHON" "$qa/fixtures.py" --generate "$qa/generated/assets/fixtures"
bash "$qa/build-android-native.sh" x86_64
gradle --version  # require 8.7
gradle -p "$qa" --no-daemon assembleDebug
# Start a fresh x86_64 API 35 emulator with official Android SDK tools and KVM.
# Create a dedicated AVD, use -no-snapshot -wipe-data -accel on, and wait for
# sys.boot_completed=1 with a bounded boot timeout. Do not use a person's AVD.
bash "$qa/run-attached-emulator.sh" emulator-5554 "$qa/app/build/outputs/apk/debug/app-debug.apk"
```

The runner checks KVM, emulator identity, API, ABI and boot state, disables Wi-Fi
and mobile data on that throwaway emulator, inspects app permissions, and
installs only the standalone package. Instrumentation requires the service to
report a UID different from the caller, waits with timeouts, checks exact input
hashes and requires empty outputs on expected refusal. The runner retrieves only
those known synthetic input and output filenames with `run-as`, verifies PDF
output independently, then uninstalls the standalone APK and cleans its scratch
directory. Dispose of the whole AVD after the test. Run arm64 separately on a
controlled arm64 device when available. Nothing is promoted into Cam Lab.

The descriptor core limits the diagnostic input to 2 MiB and writer output to
4 MiB, accepts only read-only regular input and distinct, empty, write-only
regular output, disables qpdf recovery and refuses parser warnings, limits the
post-parse page/object work, blocks interactive/signature/encryption markers,
and clears its own partial destination on write failure. The diagnostic service
runs in an isolated nonexported process with an eight-second watchdog; the
caller only passes descriptors to known packaged fixtures. These are narrow
diagnostic gates, not a fuzz-tested resource envelope for arbitrary PDFs.
Production would additionally need process/FD abuse review, real signed and
interactive interoperability fixtures, independent fault/timeout verification,
cleanup recovery, package size and repeated low-memory/device tests.

## Host C++ smoke, no Android device

Build qpdf 12.4.3 and JPEG 3.2.1 from the same release archive hashes. For a host
build use the same static/PIC/native-crypto CMake flags in
`build-android-native.sh` without NDK/toolchain/ABI arguments, and with host
compiler/linker/zlib. With qpdf and JPEG built into separate directories:

```sh
c++ -std=c++20 -Wall -Wextra -Werror -O2 \
   -I "$QPDF_SRC/include" -I "$QPDF_BUILD/include" \
   "$qa/native/rotate.cc" "$qa/native/host_main.cc" \
   "$QPDF_BUILD/libqpdf/libqpdf.a" "$JPEG_BUILD/libjpeg.a" -lz -pthread \
   -o /tmp/camlab-qpdf-core-smoke
"$QPDF_QA_PYTHON" "$qa/fixtures.py" --host /tmp/camlab-qpdf-core-smoke
```
