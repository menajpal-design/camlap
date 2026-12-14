#!/bin/sh
set -eu
here=$(CDPATH='' cd -- "$(dirname -- "$0")" && pwd)
android=$(CDPATH='' cd -- "$here/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT HUP INT TERM
javac -encoding UTF-8 -d "$work" \
    "$android/app/src/main/java/com/camlab/studio/BookGutter.java" "$here/BookGutterTest.java"
java -Djava.awt.headless=true -cp "$work" com.camlab.studio.BookGutterTest
