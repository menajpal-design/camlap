package com.camlab.studio;

/** Preview-only line layout; preserves OCR words, digits, punctuation and table separators. */
final class OcrFormatting {
    private OcrFormatting() {}

    static String preview(String source) {
        return source.replace("\r\n", "\n").replace('\r', '\n').replaceAll("\n{3,}", "\n\n");
    }
}
