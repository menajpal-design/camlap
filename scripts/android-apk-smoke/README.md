# Real Android APK cold-launch smoke (diagnostic)

Use the normal Cam Lab source and dependencies; the published smoke tested state
`32d45f068ca8a0c115fea630e1cc526347e57ec7`; no app instrumentation,
test dependency, application ID change or production source change is needed.
The **ordinary** debug APK at this baseline is ARM-only (`arm64-v8a`,
`armeabi-v7a`), so do not install it on an x86_64 runner or assume an ARM
translation bridge. The separate init script overrides only the packaging
ABI in an explicitly marked **diagnostic debug build**; it refuses other
tasks/projects. It must not be used for any public artifact or release test.
The runner is Python stdlib plus official Android SDK utilities. It exits
nonzero when an expected screen/action, offline check, or app health assertion
fails. No CI workflow is installed here.

## Runner setup and command

Use a new disposable hosted Ubuntu 24.04 x64 emulator with hardware
acceleration. The SDK must provide official platform-tools/ADB, emulator,
Build Tools 36.0.0 (`aapt2`) and Android API 35 x86_64 system image. A
official AOSP API-35 default x86_64 image with English (United States)
locale is the intended optional picker configuration. Log the installed SDK/exact system-image revisions, check
`emulator -accel-check`, and fail without usable KVM. Emulator boot or native
device behavior must not be inferred from the Java APK build.

Example from the repository root (adjust SDK root and dedicated AVD name;
prefer ephemeral scratch and timeboxed stages):

```sh
# A throwaway worktree: normal app source and dependencies; diagnostic ABI only.
# Use the existing SDK/Gradle setup and normal pinned model setup if available.
CAMLAB_DISPOSABLE_EMULATOR_QA=1 gradle -I "$PWD/scripts/android-apk-smoke/emulator-x86_64.init.gradle" \
  -p android --no-daemon :app:assembleDebug
APK=android/app/build/outputs/apk/debug/app-debug.apk
"$ANDROID_HOME/build-tools/36.0.0/apksigner" verify "$APK"
python3 scripts/android-apk-smoke/smoke.py --self-test

# After a fresh isolated API 35 x86_64 AVD is booted and unlocked:
timeout 300 python3 scripts/android-apk-smoke/smoke.py \
  --disposable-emulator --serial emulator-5554 --apk "$APK" \
  --evidence /tmp/camlab-apk-smoke-default
# Optional separate run, adding the real synthetic PDF importer/persistence path:
timeout 330 python3 scripts/android-apk-smoke/smoke.py \
  --disposable-emulator --serial emulator-5554 --apk "$APK" \
  --evidence /tmp/camlab-apk-smoke-import --synthetic-import
```

Boot the AVD with `-accel on -no-window -no-snapshot -wipe-data`; stop and
discard it after the run. Finish system onboarding and unlock/keyguard before
calling the script. Configure portrait and default font/display size; custom
launcher onboarding, oversized-font workflows, and alternate picker
implementations are not currently supported. Do not use a personal emulator
or any user's device/file/profile. Existing Cam Lab installation, including
uninstalled-but-retained package state, is a hard refusal. The test enables
airplane mode, turns Wi-Fi and mobile data off, clears logcat on this disposable
environment, installs only Cam Lab, and uninstalls it plus removes its generated
fixture on normal exit; offline settings are not restored. Nothing is sent to
external storage besides the optional synthetic PDF in the emulator Downloads.
Raw diagnostic evidence stays in the new specified local directory, not in Git.

The offline guard checks both the airplane-mode setting and
`Active default network: none` from the platform connectivity dump at entry and
before success; it fails if the system cannot report that state. This is an
offline test, not a network traffic audit.
[Android ADB documentation](https://developer.android.com/tools/adb),
[emulator acceleration](https://developer.android.com/studio/run/emulator-acceleration)
and [AOSP connectivity dump](https://android.googlesource.com/platform/packages/modules/Connectivity/+/5eb96faaf63dc953cd2192db5706eafd013311d1/service/src/com/android/server/ConnectivityService.java)
describe the primary tools/evidence.

## Acceptance

1. `aapt2` verifies the APK application ID, ordinary MainActivity launcher and
   direct x86_64 ABI. ZIP/ELF checks require Tesseract/Leptonica/JPEG,
   OpenCV, ORT and ORT JNI, ML Kit native components, and the matching C++
   runtime. File presence and architecture are not model/native-init tests.
   Fresh install, force-stop and `am start -W` must produce a running
   `com.camlab.studio` with Cam Lab brand and named Home controls in a fresh
   accessibility hierarchy—not solely an ADB return code or splash.
2. Tap Files, Tools, then Home by resource IDs and confirm their actual panels.
   Open the real PDF DocumentsUI picker via the Home PDF-import control.
   Default smoke cancels the picker with Android Back and verifies the empty
   scanner editor with present Crop/Rotate. The editor's named Back button
   must then return to Home.
3. Optional smoke creates and pushes an ephemeral, one-page PDF with no private
   data or active PDF objects, picks it by exact filename through Android's
   Downloads provider and verifies a visible editor preview with count 1/1.
   The named editor Back saves the document. It must reappear by title after
   stopping the process, cold-launching and opening it with one page. The
   default uses resource IDs across Bengali/English app labels; only the
   system Downloads drawer fallback assumes en-US. If the optional picker
   flow is unsupported on the test image, the **requested optional run fails**;
   run default separately and do not report import success.
4. Prove the process stopped, launch again offline, confirm the owned Home
   hierarchy and running app, and fail for recognizably Cam Lab crash/ANR
   events in the cleared test-window logs. Output PASS only after all selected
   assertions. This detects sampled exceptions/ANRs; it does not certify
   every background path or interaction.

Local validation: UI selector/geometry, bilingual pagination and crash-log
parser self-test passed; generated PDF independently opens/extracts with
Poppler. Built and signature-verified the ARM-only ordinary APK and the
x86_64 diagnostic override APK locally; the latter contains all expected
native components. [Hosted standalone QA workflow 49392953273](https://github.com/menajpal-design/camlap/actions/runs/49392953273)
then actually ran both the default and synthetic import routes on a KVM-backed API 35
x86_64 emulator with no active default network. Both printed PASS: real app
launch/navigation, picker and editor Back, force-stop/relaunch, and saved
synthetic PDF reopen; sampled crash/ANR logs were clear. No output APK was published.
This test is **not** a camera test, real OCR quality, PDF-native structural editing
proof, broad accessibility/locale validation, or old-install migration.
The optional reopening path tests same-version persistence only; a separate
migration fixture must populate the old released APK on a disposable emulator,
install the candidate with a matching signer without clearing data, and check
synthetic entries before/after. Do not treat `adb uninstall`/fresh install as
a migration.

## Narrow editor whitening on the actual app

The [first 360×480 dp API 35 diagnostic](https://github.com/menajpal-design/camlap/actions/runs/49398395334) detected a too-small image when the filter panel opened. The [corrected disposable x86_64 run](https://github.com/menajpal-design/camlap/actions/runs/49399476830) uses the verified editor code (QA source `764975d21e0b9a509bda9533f7dbe20452e30434`). The single-page tray hides only while tools are open on a short screen; closing restores Add and Arrange. Save stays visible. The actual image view with filters open measured 688×287 physical pixels at 2× density. Shadowed paper measured 160 → 255, with visible dark ink and red stamp; No filter returned the same initial samples. An independent saved-JPEG check found 255 paper, ink (34,34,34), and red stamp (192,42,53). It opened the saved copy offline after a process restart; the synthetic source PDF bytes were unchanged. This is not a diverse real-document, physical phone, camera, or printer check.
