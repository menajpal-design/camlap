package com.camlab.studio;

import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.RectF;
import android.graphics.pdf.PdfDocument;

import java.io.IOException;
import java.io.OutputStream;

final class PassportSheetRenderer {
    private static final float POINTS_PER_MM = PassportSheetLayout.POINTS_PER_MM;

    private PassportSheetRenderer() {}

    static Bitmap preview(Bitmap photo, PassportSheetLayout layout, boolean rotate) {
        float scale = 1100f / Math.max(layout.pageW, layout.pageH);
        Bitmap preview = Bitmap.createBitmap(Math.round(layout.pageW * scale),
                Math.round(layout.pageH * scale), Bitmap.Config.ARGB_8888);
        draw(new Canvas(preview), photo, layout, rotate, scale);
        return preview;
    }

    static void writePdf(OutputStream out, Bitmap photo, PassportSheetLayout layout,
                         boolean rotate) throws IOException {
        if (layout.rows < 1) throw new IOException("Photo layout does not fit");
        PdfDocument closeable = new PdfDocument();
        try {
            PdfDocument.Page page = closeable.startPage(new PdfDocument.PageInfo.Builder(
                    Math.round(layout.pageW * POINTS_PER_MM),
                    Math.round(layout.pageH * POINTS_PER_MM), 1).create());
            draw(page.getCanvas(), photo, layout, rotate, POINTS_PER_MM);
            closeable.finishPage(page);
            closeable.writeTo(out);
        } finally {
            closeable.close();
        }
    }

    private static void draw(Canvas c, Bitmap photo, PassportSheetLayout layout,
                             boolean rotate, float mmScale) {
        c.drawColor(Color.WHITE);
        Paint image = new Paint(Paint.FILTER_BITMAP_FLAG | Paint.ANTI_ALIAS_FLAG);
        Paint trim = new Paint(Paint.ANTI_ALIAS_FLAG);
        trim.setColor(0xff8795a5);
        trim.setStyle(Paint.Style.STROKE);
        trim.setStrokeWidth(.15f);
        c.save();
        c.scale(mmScale, mmScale);
        for (int row = 0; row < layout.rows; row++) {
            for (int col = 0; col < layout.columns; col++) {
                float x = layout.x(col), y = layout.y(row);
                c.save();
                c.translate(x, y);
                if (rotate) {
                    c.translate(layout.tileW, 0);
                    c.rotate(90);
                }
                float w = rotate ? layout.tileH : layout.tileW;
                float h = rotate ? layout.tileW : layout.tileH;
                c.drawBitmap(photo, null, new RectF(0, 0, w, h), image);
                c.restore();
                if (!layout.cutMarks) continue;
                float right = x + layout.tileW, bottom = y + layout.tileH;
                for (float cx : new float[] {x, right}) {
                    for (float cy : new float[] {y, bottom}) {
                        float sx = cx == x ? -1 : 1, sy = cy == y ? -1 : 1;
                        c.drawLine(cx + .35f * sx, cy, cx + 1.4f * sx, cy, trim);
                        c.drawLine(cx, cy + .35f * sy, cx, cy + 1.4f * sy, trim);
                    }
                }
            }
        }
        c.restore();
    }
}
