#!/bin/sh
set -eu
cd "$(dirname "$0")/../../.."
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
mkdir "$tmp/library"
javac -d "$tmp" android/app/src/main/java/com/camlab/studio/DocumentIndexCommit.java \
    android/tests/host/DocumentIndexCommitSmoke.java
java -cp "$tmp" com.camlab.studio.DocumentIndexCommitSmoke "$tmp/library"
