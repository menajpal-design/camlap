package com.camlab.studio;

public final class PassportSheetLayoutTest {
    private static void near(double actual, double expected) {
        if (Math.abs(actual - expected) > .0001) {
            throw new AssertionError("Expected " + expected + ", got " + actual);
        }
    }

    public static void main(String[] args) {
        float w = PassportSheetLayout.FOUR_PHOTO_W;
        float h = PassportSheetLayout.FOUR_PHOTO_H;
        near(w, 37.592);
        near(h, 50.292);
        for (boolean rotate : new boolean[]{false, true}) {
            PassportSheetLayout sheet = new PassportSheetLayout(297, 210, w, h, 4, 1, rotate);
            near(sheet.rows, 1);
            near(sheet.columns, 4);
            near(sheet.tileW / 25.4, rotate ? 1.98 : 1.48);
            near(sheet.tileH / 25.4, rotate ? 1.48 : 1.98);
            near(sheet.x(0), sheet.pageW - sheet.x(3) - sheet.tileW);
            for (int i = 1; i < 4; i++) {
                near(sheet.x(i) - sheet.x(i - 1) - sheet.tileW, 3.5);
            }
        }
        PassportSheetLayout tooWide = new PassportSheetLayout(101.6f, 152.4f, w, h, 4, 1, false);
        near(tooWide.rows, 0);
        near(tooWide.tileW, w);
        near(new PassportSheetLayout(297, 210, w, h, 4, 10, false).rows, 0);
        near(new PassportSheetLayout(297, 210, w, h, 4, 0, false).rows, 3);
        near(new PassportSheetLayout(297, 210, w, h, 4, 1, false).y(0), 8);
        PassportSheetLayout custom = new PassportSheetLayout(297, 210, w, h, 4, 2, false, 12, 6, false);
        near(custom.rows, 2);
        near(custom.y(0), 12);
        near(custom.y(1) - custom.y(0) - custom.tileH, 6);
        near(custom.x(1) - custom.x(0) - custom.tileW, 6);
        near(custom.tileW * PassportSheetLayout.POINTS_PER_MM, 1.48 * 72);
        near(custom.tileH * PassportSheetLayout.POINTS_PER_MM, 1.98 * 72);
        near(Math.round(custom.pageW * PassportSheetLayout.POINTS_PER_MM), 842);
        near(Math.round(custom.pageH * PassportSheetLayout.POINTS_PER_MM), 595);
        if (custom.cutMarks || !PassportSheetLayout.validSpacing(0, 0, false)
                || PassportSheetLayout.validSpacing(0, 0, true)
                || PassportSheetLayout.validSpacing(Float.NaN, 6, false)) {
            throw new AssertionError("Cut mark clearance validation failed");
        }
        PassportSheetLayout rejects = new PassportSheetLayout(297, 210, w, h, 4, 3, false, 30, 30, true);
        near(rejects.rows, 0);
        near(rejects.tileW, w);
        IdCardSheetLayout.Box front = IdCardSheetLayout.slot(true, IdCardSheetLayout.BOTH_SIDE_BY_SIDE, true);
        IdCardSheetLayout.Box back = IdCardSheetLayout.slot(false, IdCardSheetLayout.BOTH_SIDE_BY_SIDE, true);
        near(front.width, 85.6);
        near(front.height, 53.98);
        near(back.x - front.x - front.width, 10);
        near(IdCardSheetLayout.slot(false, IdCardSheetLayout.BOTH_STACKED, true).y
                - IdCardSheetLayout.slot(true, IdCardSheetLayout.BOTH_STACKED, true).y, 63.98);
        near(IdCardSheetLayout.slot(false, IdCardSheetLayout.BACK_ONLY, false).x, (210 - 85.6) / 2);
        if (IdCardSheetLayout.includes(true, IdCardSheetLayout.BACK_ONLY)
                || IdCardSheetLayout.includes(false, IdCardSheetLayout.FRONT_ONLY)) {
            throw new AssertionError("Single-sided layout must exclude the other face");
        }
        near(Math.round(210 * IdCardSheetLayout.POINTS_PER_MM), 595);
        near(Math.round(297 * IdCardSheetLayout.POINTS_PER_MM), 842);
        IdCardSheetLayout.Box matched = IdCardSheetLayout.fit(front, 4280, 2699);
        near(matched.x, front.x);
        near(matched.y, front.y);
        near(matched.width * IdCardSheetLayout.POINTS_PER_MM, 85.60 * 72 / 25.4);
        near(matched.height * IdCardSheetLayout.POINTS_PER_MM, 53.98 * 72 / 25.4);
        IdCardSheetLayout.Box fit = IdCardSheetLayout.fit(front, 800, 280);
        near(fit.width / fit.height, 800.0 / 280.0);
        System.out.println("ID photo sheet: exact four-copy A4 geometry, equal spacing, and rejection of oversized layouts passed.");
    }
}
