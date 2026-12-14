# Disposable Android passport file smoke

Run the workflow on the literal `camlab/qa-android-passport-file-smoke-picker` branch
with one QA-only commit atop `57f445004b381543ecbaebfa49ca6258933e2163`
(current Android source baseline `5134bc92404eb63d348085e49d35105259efefe4`). It reuses the existing tested QA
debug x86_64 Gradle override, JNI verification and fresh official AOSP API 35
emulator guard. The normal ARM release build, app ID, source and dependencies
are unchanged. No release, camera, user handset or personal photo is involved.

The Python test navigates Home -> ID photo -> Gallery -> system picker,
indexes a deterministic non-person two-band PNG in Downloads via Android's
scan-file broadcast and verifies the sole public image row through MediaStore.
It selects the sole visible Photo Picker thumbnail (AOSP's
[`icon_thumbnail` CTS selector](https://android.googlesource.com/platform/cts/+/afa92427f1f9f80685d5eb447f376175df876921/tests/PhotoPicker/src/android/photopicker/cts/util/PhotoPickerUiUtils.java)
or explicit photo accessibility description), or its exact named DocumentsUI
row when Android resolves Gallery to DocumentsUI. It then applies the
existing Four A4 preset, and calls the real single-photo dialog. It checks PNG
at 444×594/300 DPI under 2048 KiB and JPEG at 222×297/150 DPI under 128 KiB.
It reads each completed Android DocumentsUI save with Pillow independently,
checking MIME, pixels including color bands, dimensions, stored density, byte
count and cap. A 1 KiB cap at the same PNG settings must leave the export
control usable without any ready or destination dialog or new file. It checks
original SHA, A4 summary, saved Last Size state if present, offline state
and crash/ANR monitors. A4 PDF pixels/physical layout and face segmentation
quality are not tested.

Locally, use an already booted **fresh disposable** en-US AOSP API 35 x86_64
KVM emulator, official SDK and the QA debug APK. Never run on an existing app
install, real phone, or emulator with valuable data. Run
`python3 scripts/android-passport-smoke/passport.py --disposable-emulator --serial emulator-5554 --apk PATH --evidence NEW_DIR`.
For the host-only fixture and artifact-validator test without an emulator:
`python3 scripts/android-passport-smoke/passport.py --self-test`. The runner
keeps UI hierarchies and synthetic saved bytes locally without uploading them.
OEM gallery/SAF variants and real hardware are not assumed supported by this
automation. On a picker failure, the runner prints a bounded outline of
allowlisted resource IDs and labels, not the raw hierarchy; do not bypass with a seeded Bitmap or hand-written output. The
portrait constructor may initialize bundled native face/segmentation code on
its first invocation. The no-person fixture intentionally relies only on the
original-background rendering fallback, with no downloaded person model.

Save is selected only while the exact generated name is visible in the same
DocumentsUI package. The harness allows
[AOSP's framework Save button ID](https://android.googlesource.com/platform/frameworks/base/+/ff38f6a699184102500b7c0c7a33b310cc4d8e38/packages/DocumentsUI/src/com/android/documentsui/SaveFragment.java),
or an explicit enabled Save label. If the footer is missing, the harness
can dismiss one shown soft keyboard only while the verified filename field
has focus. A second bounded failure summary reports footer resource IDs and
boolean name/focus/button flags without displaying the filename.
