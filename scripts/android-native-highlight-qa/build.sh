#!/usr/bin/env bash
set -euo pipefail
[[ $# == 1 && ${CAMLAB_DISPOSABLE_EMULATOR_QA:-} == 1 ]]
sdk=${ANDROID_HOME:-${ANDROID_SDK_ROOT:-}}
test -n "$sdk"
jar=${CAMLAB_QA_ANDROID_JAR:-"$sdk/platforms/android-36.1/android.jar"}
bt="$sdk/build-tools/36.0.0"
here=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
test ! -e "$1"
mkdir -p -- "$1"
out=$(cd -- "$1" && pwd)
scratch=$(mktemp -d)
trap 'rm -rf -- "$scratch"' EXIT
mkdir "$scratch/classes" "$scratch/dex"
javac --release 17 -classpath "$jar" -d "$scratch/classes" "$here/Probe.java"
"$bt/d8" --min-api 36 --lib "$jar" --output "$scratch/dex" "$scratch/classes/com/camlab/pdfnoticeqa/Probe.class"
"$bt/aapt2" link --manifest "$here/AndroidManifest.xml" -I "$jar" -o "$scratch/base.apk"
(cd "$scratch/dex"; zip -q -j "$scratch/base.apk" classes.dex)
"$bt/zipalign" -f 4 "$scratch/base.apk" "$scratch/aligned.apk"
keytool -genkeypair -noprompt -keystore "$scratch/test.jks" -alias proof -storepass android -keypass android   -keyalg RSA -keysize 2048 -validity 14 -dname 'CN=Cam Lab disposable SDK PDF QA only'
"$bt/apksigner" sign --ks "$scratch/test.jks" --ks-pass pass:android --key-pass pass:android   --out "$out/probe.apk" "$scratch/aligned.apk"
"$bt/apksigner" verify "$out/probe.apk"
