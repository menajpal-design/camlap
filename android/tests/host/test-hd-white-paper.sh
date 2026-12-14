#!/bin/sh
set -eu
android="$(CDPATH='' cd -- "$(dirname -- "$0")/../.." && pwd)"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT HUP INT TERM
src="$android/app/src/main/java/com/camlab/studio"
javac -d "$tmp" "$src/ScanImageGeometry.java" "$src/DocumentWhitening.java" "$src/HdWhitePaperPolicy.java" \
    "$android/tests/host/HdWhitePaperPolicyTest.java"
java -Djava.awt.headless=true -cp "$tmp" com.camlab.studio.HdWhitePaperPolicyTest
