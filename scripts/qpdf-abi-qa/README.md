# Throwaway Android qpdf ABI diagnostic

This is a preflight, **not** an app feature, PDF parser test, or release workflow.
Only the literal `camlab/qa-android-qpdf-abi` branch runs the jobs, including a
manual dispatch if GitHub makes the workflow selectable. A manual dispatch from
another ref skips the jobs. Use an unprotected throwaway ref; never use a release
ref. The workflow requests contents-read only, leaves no checkout credentials,
and has no APK, signing, artifact upload, or publishing job. Production Gradle,
Android manifest and app sources are unchanged.

Each matrix runner uses the already-installed exact Android NDK
`29.0.14206865` for API 24 and one ABI (`arm64-v8a` or `x86_64`).
The build downloads only the official [qpdf 12.4.3 release source](https://github.com/qpdf/qpdf/releases/tag/v12.4.3)
and [libjpeg-turbo 3.2.1 source](https://github.com/libjpeg-turbo/libjpeg-turbo/releases/tag/3.2.1).
It checks exact lengths and pinned SHA-256 before extraction. The qpdf
dependency stays static inside a disposable JNI shared library, alongside
static JPEG and the NDK C++ runtime; Android supplies zlib. The exported
JNI marker only references qpdf's version string. It never opens a file,
initializes a parser or mutates a PDF. Nothing is linked into Cam Lab.
Static native crypto is configured solely to satisfy qpdf compilation, not to
enable protected-PDF editing.

Review the logs for the caught exact NDK revision, compiler target, cmake/ninja
versions, source SHA checks, and each diagnostic library's architecture,
SONAME, strict system DT_NEEDED allowlist (no network libraries, host glibc or
second shared libc++), PT_LOAD alignment and sole exported code symbol.
Hash/size, duration and disk information are diagnostic only. Successful
cross-linking cannot prove JNI loading, Android sandbox behavior, runtime PDF
editing, or 16 KiB APK zip alignment; this job never produces an APK. A static
dependency allowlist is not an Android network-behavior test.

Local preflight without an NDK or downloads:

```sh
bash -n scripts/qpdf-abi-qa/build.sh
python3 scripts/qpdf-abi-qa/verify_elf.py --self-test
```

If a runner lacks the exact NDK, the job intentionally fails before downloads.
It also requires 3 GiB free in the runner's temporary workspace. Use a separate
throwaway emulator or handset validation effort before considering any runtime
integration.
