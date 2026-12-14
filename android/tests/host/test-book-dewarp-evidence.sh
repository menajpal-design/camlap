#!/bin/sh
set -eu
here=$(CDPATH='' cd -- "$(dirname -- "$0")" && pwd)
android=$(CDPATH='' cd -- "$here/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT HUP INT TERM
cat > "$work/Test.java" <<'JAVA'
package com.camlab.studio;
public class Test {
    public static void main(String[] args) {
        if (!BookDewarpEvidence.hasArch(.035f, -.038f)
                || BookDewarpEvidence.hasArch(0, 0)
                || BookDewarpEvidence.hasArch(.008f, -.008f)
                || BookDewarpEvidence.hasArch(.035f, 0)
                || BookDewarpEvidence.hasArch(.09f, .03f)
                || BookDewarpEvidence.hasArch(Float.NaN, .03f))
            throw new AssertionError("Unexpected dewarp evidence outcome");
        System.out.println("Book dewarp flat, weak, strong and invalid evidence checks passed");
    }
}
JAVA
javac -d "$work" "$android/app/src/main/java/com/camlab/studio/BookDewarpEvidence.java" "$work/Test.java"
java -cp "$work" com.camlab.studio.Test
