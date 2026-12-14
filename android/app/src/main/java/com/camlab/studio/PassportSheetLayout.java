package com.camlab.studio;

/** Physical dimensions in millimetres. Never scale a photo to force it into a sheet. */
final class PassportSheetLayout {
    static final float FOUR_PHOTO_W = 1.48f * 25.4f;
    static final float FOUR_PHOTO_H = 1.98f * 25.4f;
    static final float GAP = 3.5f;
    static final float MARGIN = 8;
    final float pageW, pageH, tileW, tileH, startX;
    final int columns, rows;
    final float margin, gap;
    final boolean cutMarks;
    static final float POINTS_PER_MM = 72f / 25.4f;

    PassportSheetLayout(float pageW, float pageH, float photoW, float photoH,
                        int columns, int requestedRows, boolean rotate) {
        this(pageW, pageH, photoW, photoH, columns, requestedRows, rotate, MARGIN, GAP, true);
    }

    static boolean validSpacing(float margin, float gap, boolean cutMarks) {
        return margin >= (cutMarks ? 1.5f : 0) && margin <= 30 &&
                gap >= (cutMarks ? 3 : 0) && gap <= 30;
    }

    PassportSheetLayout(float pageW, float pageH, float photoW, float photoH,
                        int columns, int requestedRows, boolean rotate,
                        float margin, float gap, boolean cutMarks) {
        if (!validSpacing(margin, gap, cutMarks)) throw new IllegalArgumentException("Invalid sheet spacing");
        this.margin = margin;
        this.gap = gap;
        this.cutMarks = cutMarks;
        this.pageW = pageW;
        this.pageH = pageH;
        this.columns = columns;
        tileW = rotate ? photoH : photoW;
        tileH = rotate ? photoW : photoH;
        float gridW = columns * tileW + (columns - 1) * gap;
        int maxRows = (int) Math.floor((pageH - margin * 2 + gap) / (tileH + gap));
        rows = gridW > pageW - margin * 2 || maxRows < 1 || requestedRows > maxRows
                ? 0 : requestedRows == 0 ? maxRows : requestedRows;
        startX = (pageW - gridW) / 2;
    }

    float x(int column) { return startX + column * (tileW + gap); }
    float y(int row) { return margin + row * (tileH + gap); }
}
