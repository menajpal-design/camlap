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
        String source = "ফি ১২.৫০ টাকা\tDEMO-5X  \r\n\n\r\nDo not pay on 2030-04-12.\r?";
        String expected = "ফি ১২.৫০ টাকা\tDEMO-5X  \n\nDo not pay on 2030-04-12.\n?";
        String result = OcrFormatting.preview(source);
        if (!result.equals(expected) || !OcrFormatting.preview(result).equals(result)
                || !OcrFormatting.preview("").isEmpty() || !source.contains("\r\n"))
            throw new AssertionError("OCR format preview changed protected content or was not idempotent");
        System.out.println("OCR format preview preserves mixed-script content and table separators");
    }
}
JAVA
javac -encoding UTF-8 -d "$work" "$android/app/src/main/java/com/camlab/studio/OcrFormatting.java" "$work/Test.java"
java -cp "$work" com.camlab.studio.Test
