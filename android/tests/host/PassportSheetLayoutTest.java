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
        IdCardSheetLayout.Box front = IdCardSheetLayout.slot(true, IdCardSheetLayout.BOTH_SIDE_BY_SIDE, true);
        IdCardSheetLayout.Box back = IdCardSheetLayout.slot(false, IdCardSheetLayout.BOTH_SIDE_BY_SIDE, true);
        near(front.width, 85.6);
        near(front.height, 54);
        near(back.x - front.x - front.width, 10);
        near(IdCardSheetLayout.slot(false, IdCardSheetLayout.BOTH_STACKED, true).y
                - IdCardSheetLayout.slot(true, IdCardSheetLayout.BOTH_STACKED, true).y, 64);
        near(IdCardSheetLayout.slot(false, IdCardSheetLayout.BACK_ONLY, false).x, (210 - 85.6) / 2);
        if (IdCardSheetLayout.includes(true, IdCardSheetLayout.BACK_ONLY)
                || IdCardSheetLayout.includes(false, IdCardSheetLayout.FRONT_ONLY)) {
            throw new AssertionError("Single-sided layout must exclude the other face");
        }
        IdCardSheetLayout.Box fit = IdCardSheetLayout.fit(front, 800, 280);
        near(fit.width / fit.height, 800.0 / 280.0);
        System.out.println("ID photo sheet: exact four-copy A4 geometry, equal spacing, and rejection of oversized layouts passed.");
    }
}
