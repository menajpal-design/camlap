#!/bin/sh
set -eu
cd "$(dirname "$0")/../../.."
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
mkdir "$tmp/library"
javac -d "$tmp" android/app/src/main/java/com/camlab/studio/LegacyBackupRestore.java \
    android/tests/host/LegacyBackupRestoreSmoke.java
java -cp "$tmp" com.camlab.studio.LegacyBackupRestoreSmoke "$tmp/library"
