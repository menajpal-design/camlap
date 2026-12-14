package com.camlab.studio;

import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.RectF;
import android.graphics.pdf.PdfDocument;

import java.io.IOException;
import java.io.OutputStream;

/** Direct physical PDF placement; the display/JPG raster is not used for printing. */
final class IdCardSheetRenderer {
    private IdCardSheetRenderer() {}

    static void writePdf(OutputStream out, Bitmap front, Bitmap back, int mode) throws IOException {
        if (!IdCardSheetLayout.includes(true, mode)) front = null;
        if (!IdCardSheetLayout.includes(false, mode)) back = null;
        if (front == null && back == null) throw new IOException("No selected card image");
        final float pt = IdCardSheetLayout.POINTS_PER_MM;
        PdfDocument pdf = new PdfDocument();
        try {
            PdfDocument.Page page = pdf.startPage(new PdfDocument.PageInfo.Builder(
                    Math.round(IdCardSheetLayout.A4_WIDTH_MM * pt),
                    Math.round(IdCardSheetLayout.A4_HEIGHT_MM * pt), 1).create());
            try {
                Canvas canvas = page.getCanvas();
                canvas.drawColor(Color.WHITE);
                canvas.scale(pt, pt);
                Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);
                if (front != null) draw(canvas, front, IdCardSheetLayout.slot(true, mode, back != null), paint);
                if (back != null) draw(canvas, back, IdCardSheetLayout.slot(false, mode, front != null), paint);
            } finally {
                pdf.finishPage(page);
            }
            pdf.writeTo(out);
        } finally {
            pdf.close();
        }
    }

    private static void draw(Canvas canvas, Bitmap image, IdCardSheetLayout.Box slot, Paint paint) {
        IdCardSheetLayout.Box box = IdCardSheetLayout.fit(slot, image.getWidth(), image.getHeight());
        canvas.drawBitmap(image, null, new RectF(box.x, box.y, box.x + box.width, box.y + box.height), paint);
    }
}
