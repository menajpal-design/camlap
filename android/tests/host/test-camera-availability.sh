#!/bin/sh
set -eu
android="$(CDPATH='' cd -- "$(dirname -- "$0")/../.." && pwd)"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT HUP INT TERM
javac -d "$tmp" "$android/app/src/main/java/com/camlab/studio/CameraAvailabilityPolicy.java" \
    "$android/tests/host/CameraAvailabilityPolicyTest.java"
java -cp "$tmp" com.camlab.studio.CameraAvailabilityPolicyTest
