package com.camlab.studio;

/** Physical dimensions in millimetres. Never scale a photo to force it into a sheet. */
final class PassportSheetLayout {
    static final float FOUR_PHOTO_W = 1.48f * 25.4f;
    static final float FOUR_PHOTO_H = 1.98f * 25.4f;
    static final float GAP = 3.5f;
    static final float MARGIN = 8;
    final float pageW, pageH, tileW, tileH, startX;
    final int columns, rows;

    PassportSheetLayout(float pageW, float pageH, float photoW, float photoH,
                        int columns, int requestedRows, boolean rotate) {
        this.pageW = pageW;
        this.pageH = pageH;
        this.columns = columns;
        tileW = rotate ? photoH : photoW;
        tileH = rotate ? photoW : photoH;
        float gridW = columns * tileW + (columns - 1) * GAP;
        int maxRows = (int) Math.floor((pageH - MARGIN * 2 + GAP) / (tileH + GAP));
        rows = gridW > pageW - MARGIN * 2 || maxRows < 1 || requestedRows > maxRows
                ? 0 : requestedRows == 0 ? maxRows : requestedRows;
        startX = (pageW - gridW) / 2;
    }

    float x(int column) { return startX + column * (tileW + GAP); }
    float y(int row) { return MARGIN + row * (tileH + GAP); }
}
