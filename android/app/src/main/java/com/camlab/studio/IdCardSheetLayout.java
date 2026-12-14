package com.camlab.studio;

/** Physical ID-1 card positions, independent of display density or bitmap resolution. */
final class IdCardSheetLayout {
    static final float A4_WIDTH_MM = 210f;
    static final float A4_HEIGHT_MM = 297f;
    static final float CARD_WIDTH_MM = 85.6f;
    static final float CARD_HEIGHT_MM = 53.98f;
    static final float POINTS_PER_MM = 72f / 25.4f;
    static final int BOTH_STACKED = 0, BOTH_SIDE_BY_SIDE = 1, FRONT_ONLY = 2, BACK_ONLY = 3;
    private static final float GAP_MM = 10f;
    private static final float TOP_MM = 24f;

    static final class Box {
        final float x, y, width, height;
        Box(float x, float y, float width, float height) {
            this.x = x; this.y = y; this.width = width; this.height = height;
        }
    }

    private IdCardSheetLayout() {}

    static boolean includes(boolean front, int mode) {
        return front ? mode != BACK_ONLY : mode != FRONT_ONLY;
    }

    static Box slot(boolean front, int mode, boolean otherPresent) {
        float x = (A4_WIDTH_MM - CARD_WIDTH_MM) / 2f;
        float y = TOP_MM;
        if (otherPresent && (mode == BOTH_STACKED || mode == BOTH_SIDE_BY_SIDE)) {
            if (mode == BOTH_STACKED && !front) y += CARD_HEIGHT_MM + GAP_MM;
            if (mode == BOTH_SIDE_BY_SIDE) x += (front ? -1f : 1f) * (CARD_WIDTH_MM + GAP_MM) / 2f;
        }
        return new Box(x, y, CARD_WIDTH_MM, CARD_HEIGHT_MM);
    }

    /** Keep all image pixels within the card area without changing their aspect ratio. */
    static Box fit(Box slot, int pixelWidth, int pixelHeight) {
        if (pixelWidth <= 0 || pixelHeight <= 0) throw new IllegalArgumentException("Empty card image");
        float s = Math.min(slot.width / pixelWidth, slot.height / pixelHeight);
        float w = pixelWidth * s, h = pixelHeight * s;
        return new Box(slot.x + (slot.width - w) / 2f, slot.y + (slot.height - h) / 2f, w, h);
    }
}
