#!/usr/bin/env bash
set -euo pipefail
[[ $# -eq 3 && ${CAMLAB_DISPOSABLE_EMULATOR_QA:-} == 1 ]] ||
  { echo "Opt-in required: $0 OLD_WORKTREE NEW_WORKTREE NEW_OUTPUT_DIR" >&2; exit 2; }
here=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
old=$(cd -- "$1" && pwd -P)
new=$(cd -- "$2" && pwd -P)
[[ "$old" != "$new" && ! -e "$3" ]]
check() {
    [[ $(git -C "$1" rev-parse HEAD) == "$2" ]]
    [[ $(git -C "$1" rev-parse --show-toplevel) == "$1" ]]
    [[ -z $(git -C "$1" status --porcelain=v1 --untracked-files=normal -- android) ]]
}
check "$old" e0432c2755f7df89b9bc8959776ee0392005021d
check "$new" 32d45f068ca8a0c115fea630e1cc526347e57ec7
umask 077
mkdir -- "$3"
out=$(cd -- "$3" && pwd -P)
tmp=$(mktemp -d "${RUNNER_TEMP:-/tmp}/camlab-smoke-key-XXXXXX")
trap 'rm -rf -- "$tmp"' EXIT
export CAMLAB_UPDATE_SMOKE_KEYSTORE="$tmp/qa.jks"
keytool -genkeypair -noprompt -storetype JKS -keystore "$CAMLAB_UPDATE_SMOKE_KEYSTORE" \
    -alias camlab-update-smoke -storepass android -keypass android -keyalg RSA -keysize 2048 \
    -validity 14 -dname 'CN=Cam Lab disposable update smoke only'
extra=()
if [[ -n ${CAMLAB_QA_CACHE_INIT:-} ]]; then extra+=(-I "$CAMLAB_QA_CACHE_INIT"); fi
if [[ ${CAMLAB_GRADLE_OFFLINE:-0} == 1 ]]; then extra+=(--offline); fi
build() {
    CAMLAB_UPDATE_SMOKE_REVISION="$2" "${GRADLE_BIN:-gradle}" "${extra[@]}" \
        -I "$here/update-debug.init.gradle" --no-daemon -p "$1/android" :app:assembleDebug
    cp -- "$1/android/app/build/outputs/apk/debug/app-debug.apk" "$out/$2.apk"
    sha256sum "$out/$2.apk"
}
build "$old" baseline
build "$new" candidate
