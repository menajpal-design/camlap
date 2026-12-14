package com.camlab.studio;

final class BookDewarpEvidence {
    private BookDewarpEvidence() {}

    static boolean hasArch(float top, float bottom) {
        return Math.abs(top) >= .012f && Math.abs(top) <= .07f
                && Math.abs(bottom) >= .012f && Math.abs(bottom) <= .07f;
    }
}
