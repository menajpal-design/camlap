#!/bin/sh
set -eu
base="$(CDPATH='' cd -- "$(dirname -- "$0")/../../.." && pwd)"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT HUP INT TERM
javac -d "$tmp" "$base/android/app/src/main/java/com/camlab/studio/PassportSheetLayout.java" \
    "$base/android/app/src/main/java/com/camlab/studio/IdCardSheetLayout.java" \
    "$base/android/tests/host/PassportSheetLayoutTest.java"
java -cp "$tmp" com.camlab.studio.PassportSheetLayoutTest
