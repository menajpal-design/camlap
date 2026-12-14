#!/bin/sh
set -eu
android="$(CDPATH='' cd -- "$(dirname -- "$0")/../.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT HUP INT TERM
javac -encoding UTF-8 -d "$work" \
  "$android/app/src/main/java/com/camlab/studio/DocumentWhitening.java" \
  "$android/tests/host/DocumentWhiteningTest.java"
java -Djava.awt.headless=true -cp "$work" com.camlab.studio.DocumentWhiteningTest "$@"
