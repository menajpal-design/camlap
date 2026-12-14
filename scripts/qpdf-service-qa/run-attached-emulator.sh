#!/usr/bin/env bash
# Supply a freshly booted, disconnected API35 x86_64 throwaway emulator only.
set -euo pipefail
here=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
serial=${1:-}
apk=${2:-}
python_bin=${QPDF_QA_PYTHON:-python3}
[[ "$serial" =~ ^emulator-[0-9]+$ && -r "$apk" ]] || {
  echo "Usage: $0 emulator-NNNN path/to/standalone-diagnostic.apk" >&2; exit 2;
}
[[ -c /dev/kvm && -r /dev/kvm && -w /dev/kvm ]] || { echo 'Usable emulator KVM required' >&2; exit 1; }
sdk=${ANDROID_HOME:-${ANDROID_SDK_ROOT:-}}
adb="$sdk/platform-tools/adb"
emulator="$sdk/emulator/emulator"
[[ -x "$adb" && -x "$emulator" ]]
"$emulator" -accel-check
run=("$adb" -s "$serial")
[[ $("${run[@]}" shell getprop ro.kernel.qemu | tr -d '\r') == 1 ]]
[[ $("${run[@]}" shell getprop ro.build.version.sdk | tr -d '\r') == 35 ]]
[[ $("${run[@]}" shell getprop ro.product.cpu.abi | tr -d '\r') == x86_64 ]]
[[ $("${run[@]}" shell getprop sys.boot_completed | tr -d '\r') == 1 ]]
pkg=com.camlab.diagnostic.qpdf
work=$(mktemp -d "${RUNNER_TEMP:-${TMPDIR:-/tmp}}/camlab-qpdf-service-XXXXXX")
trap '"${run[@]}" uninstall "$pkg" >/dev/null 2>&1 || true; rm -rf -- "$work"' EXIT
"${run[@]}" shell svc wifi disable
"${run[@]}" shell svc data disable
"${run[@]}" install "$apk"
"${run[@]}" shell dumpsys package "$pkg" > "$work/package.txt"
if grep -Fq 'android.permission.INTERNET' "$work/package.txt"; then
  echo 'Diagnostic APK unexpectedly requests INTERNET' >&2
  exit 1
fi
timeout 135 "${run[@]}" shell am instrument -w -r "$pkg/.RotationInstrumentation" | tr -d "\r" | tee "$work/instrumentation.txt"
grep -Fq 'PASS: isolated service, 2 rotations, 8 refused, fixture hashes unchanged.' "$work/instrumentation.txt"
grep -Fxq 'INSTRUMENTATION_CODE: -1' "$work/instrumentation.txt"
mkdir "$work/results"
for file in plain.input.pdf cw.output.pdf ccw.output.pdf; do
  "${run[@]}" exec-out run-as "$pkg" cat "files/smoke/$file" > "$work/results/$file"
done
for id in encrypted encrypted-empty perm sig form widget javascript malformed; do
  for suffix in input output; do
    name="$id.$suffix.pdf"
    "${run[@]}" exec-out run-as "$pkg" cat "files/smoke/$name" > "$work/results/$name"
  done
done
"$python_bin" "$here/fixtures.py" --verify "$here/generated/assets/fixtures" "$work/results"
echo 'Android diagnostic passed. Standalone APK uninstalled; no PDFs released.'
