#!/bin/sh
set -eu
android="$(CDPATH='' cd -- "$(dirname -- "$0")/../.." && pwd)"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT HUP INT TERM
javac -d "$tmp" "$android/app/src/main/java/com/camlab/studio/EncodedScanStaging.java" \
    "$android/tests/host/EncodedScanStagingTest.java"
java -Djava.awt.headless=true -cp "$tmp" com.camlab.studio.EncodedScanStagingTest
