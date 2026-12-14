package com.camlab.studio;

import android.app.Activity;
import android.content.ContentValues;
import android.content.Context;
import android.content.Intent;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.RectF;
import android.graphics.Typeface;
import android.graphics.pdf.PdfDocument;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.CancellationSignal;
import android.os.Environment;
import android.os.ParcelFileDescriptor;
import android.print.PageRange;
import android.print.PrintAttributes;
import android.print.PrintDocumentAdapter;
import android.print.PrintDocumentInfo;
import android.print.PrintManager;
import android.provider.MediaStore;
import android.text.Html;
import android.text.Layout;
import android.text.StaticLayout;
import android.text.TextPaint;

import androidx.core.content.FileProvider;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.OutputStream;
import java.util.List;

public final class NativePdfUtils {

    private NativePdfUtils() {}

    public static File getExportsDir(Context ctx) {
        File dir = new File(ctx.getFilesDir(), "exports");
        if (!dir.exists()) dir.mkdirs();
        return dir;
    }

    /**
     * Generate crisp custom-dimension PDF natively using android.graphics.pdf.PdfDocument,
     * store inside app vault AND save copy to device Downloads/camlab folder.
     */
    public static File saveBitmapsToPdf(Context ctx, List<Bitmap> pages, String fileName, boolean isA4) throws Exception {
        return saveBitmapsToPdf(ctx, pages, fileName, isA4 ? 210f : 152.4f, isA4 ? 297f : 101.6f);
    }

    public static File saveBitmapsToPdf(Context ctx, List<Bitmap> pages, String fileName, float sheetMmW, float sheetMmH) throws Exception {
        if (pages == null || pages.isEmpty()) return null;

        int pageW = Math.max(72, Math.round((Math.max(40f, sheetMmW) / 25.4f) * 72f));
        int pageH = Math.max(72, Math.round((Math.max(40f, sheetMmH) / 25.4f) * 72f));

        PdfDocument pdf = new PdfDocument();
        Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);

        for (int i = 0; i < pages.size(); i++) {
            Bitmap bmp = pages.get(i);
            PdfDocument.PageInfo info = new PdfDocument.PageInfo.Builder(pageW, pageH, i + 1).create();
            PdfDocument.Page page = pdf.startPage(info);
            Canvas c = page.getCanvas();

            float scale = Math.min((float) pageW / bmp.getWidth(), (float) pageH / bmp.getHeight());
            float dw = bmp.getWidth() * scale;
            float dh = bmp.getHeight() * scale;
            float dx = (pageW - dw) * 0.5f;
            float dy = (pageH - dh) * 0.5f;
            c.drawBitmap(bmp, null, new RectF(dx, dy, dx + dw, dy + dh), paint);

            if (pages.size() > 1) {
                Paint footerPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
                footerPaint.setColor(android.graphics.Color.parseColor("#64748B"));
                footerPaint.setTextSize(9f);
                footerPaint.setTextAlign(Paint.Align.RIGHT);
                c.drawText("camlab  •  Page " + (i + 1) + " / " + pages.size(), pageW - 18f, pageH - 10f, footerPaint);
            }
            pdf.finishPage(page);
        }

        File outFile = new File(getExportsDir(ctx), fileName);
        try (FileOutputStream fos = new FileOutputStream(outFile)) {
            pdf.writeTo(fos);
        }
        pdf.close();

        copyToPublicDownloads(ctx, outFile, fileName, "application/pdf");
        return outFile;
    }

    /** Exports the visible scan plus searchable Bengali/English OCR line text. */
    static File saveSearchableScanPdf(Context ctx, List<Bitmap> pages, String fileName,
                                       float sheetMmW, float sheetMmH, int jpegQuality) throws Exception {
        if (pages.isEmpty()) throw new IOException("No pages to export");
        int pageW = Math.max(72, Math.round((Math.max(40f, sheetMmW) / 25.4f) * 72f));
        int pageH = Math.max(72, Math.round((Math.max(40f, sheetMmH) / 25.4f) * 72f));
        File outFile = new File(getExportsDir(ctx), fileName);
        File staging = File.createTempFile("searchable_scan_", ".pdf", getExportsDir(ctx));
        try {
            int lines = 0;
            try (SearchableScanPdf pdf = new SearchableScanPdf(staging, pageW, pageH)) {
                for (Bitmap bitmap : pages) {
                    if (Thread.currentThread().isInterrupted()) throw new InterruptedException();
                    List<SearchableScanPdf.Line> text = BengaliOcrEngine.recognizeLines(ctx, bitmap);
                    ByteArrayOutputStream jpg = new ByteArrayOutputStream();
                    Bitmap opaque = bitmap;
                    try {
                        if (bitmap.hasAlpha()) {
                            opaque = Bitmap.createBitmap(bitmap.getWidth(), bitmap.getHeight(), Bitmap.Config.ARGB_8888);
                            Canvas white = new Canvas(opaque);
                            white.drawColor(Color.WHITE);
                            white.drawBitmap(bitmap, 0f, 0f, null);
                        }
                        if (!opaque.compress(Bitmap.CompressFormat.JPEG, jpegQuality, jpg)) {
                            throw new IOException("Could not encode a scan page");
                        }
                        pdf.addPage(jpg.toByteArray(), bitmap.getWidth(), bitmap.getHeight(), text);
                        lines += text.size();
                    } finally {
                        if (opaque != bitmap) opaque.recycle();
                    }
                }
                if (lines == 0) throw new IOException("No searchable text recognized in this scan");
                pdf.finish();
            }
            if (!staging.renameTo(outFile)) throw new IOException("Could not finish saving the PDF");
        } finally {
            if (staging.exists()) staging.delete();
        }
        copyToPublicDownloads(ctx, outFile, fileName, "application/pdf");
        return outFile;
    }

    /**
     * Stitches multiple scanned pages vertically into one continuous Long Image (.jpg).
     */
    public static File exportLongImage(Context ctx, List<Bitmap> pages, String fileName) throws Exception {
        if (pages == null || pages.isEmpty()) return null;
        int targetW = 1080;
        int gap = 16;
        int totalH = gap;
        for (Bitmap b : pages) {
            int scaledH = Math.round(b.getHeight() * ((float) targetW / b.getWidth()));
            totalH += scaledH + gap;
        }
        totalH = Math.min(totalH, 14000); // Guard against OOM on huge page counts
        Bitmap longBmp = Bitmap.createBitmap(targetW, Math.max(100, totalH), Bitmap.Config.ARGB_8888);
        Canvas c = new Canvas(longBmp);
        c.drawColor(android.graphics.Color.parseColor("#F1F5F9"));
        Paint p = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);
        int curY = gap;
        for (Bitmap b : pages) {
            int scaledH = Math.round(b.getHeight() * ((float) targetW / b.getWidth()));
            if (curY + scaledH > totalH) break;
            c.drawBitmap(b, null, new RectF(12, curY, targetW - 12, curY + scaledH), p);
            curY += scaledH + gap;
        }
        return saveBitmapImage(ctx, longBmp, fileName, Bitmap.CompressFormat.JPEG);
    }

    /** Exports editable OCR text as Word .docx (not layout reconstruction). */
    public static File exportToWordDocx(Context ctx, String title, String text, String fileName) throws Exception {
        File out = new File(getExportsDir(ctx), fileName);
        try (FileOutputStream stream = new FileOutputStream(out)) {
            NativeOfficeWriter.writeDocx(stream, title, text);
        } catch (Exception e) {
            out.delete();
            throw e;
        }
        copyToPublicDownloads(ctx, out, fileName, NativeOfficeWriter.DOCX);
        return out;
    }

    static final class ScanWordExport {
        final File file;
        final int blankPages;

        ScanWordExport(File file, int blankPages) {
            this.file = file;
            this.blankPages = blankPages;
        }
    }

    static ScanWordExport exportScanWordDocx(Context ctx, List<Bitmap> pages, String name,
                                              boolean letter) throws IOException {
        File dir = getExportsDir(ctx);
        File temporary = File.createTempFile("ocr_pages_", ".tmp", dir);
        try {
            int blank;
            try (FileOutputStream stream = new FileOutputStream(temporary)) {
                blank = NativeOfficeWriter.writeStructuredDocx(stream, pages.size(), letter, index -> {
                    try {
                        return BengaliOcrEngine.recognizeParagraphs(ctx, pages.get(index));
                    } catch (IOException ex) {
                        throw new IOException("পৃষ্ঠা " + (index + 1) + ": " + ex.getMessage(), ex);
                    }
                });
            }
            File out = new File(dir, name);
            if (!temporary.renameTo(out)) throw new IOException("Could not finish saving the Word document");
            copyToPublicDownloads(ctx, out, name, NativeOfficeWriter.DOCX);
            return new ScanWordExport(out, blank);
        } finally {
            temporary.delete();
        }
    }

    /** Exports OCR lines and detected text columns as Excel .xlsx. */
    public static File exportToExcelXlsx(Context ctx, String text, String fileName) throws Exception {
        File out = new File(getExportsDir(ctx), fileName);
        try (FileOutputStream stream = new FileOutputStream(out)) {
            NativeOfficeWriter.writeXlsx(stream, text);
        } catch (Exception e) {
            out.delete();
            throw e;
        }
        copyToPublicDownloads(ctx, out, fileName, NativeOfficeWriter.XLSX);
        return out;
    }

    /**
     * Exports OCR text / table rows into an Excel-compatible UTF-8 CSV (.csv) spreadsheet.
     */
    public static File exportToExcelCsv(Context ctx, String ocrText, String fileName) throws Exception {
        StringBuilder sb = new StringBuilder("\uFEFFRow,Column 1,Column 2,Column 3\n");
        String[] lines = (ocrText == null ? "" : ocrText).split("\\r?\\n");
        int rowNum = 1;
        for (String line : lines) {
            String trimmed = line.trim();
            if (trimmed.isEmpty()) continue;
            String[] cols = trimmed.split("\\s{2,}|\\t|,");
            sb.append(rowNum++).append(",");
            for (int i = 0; i < Math.min(3, cols.length); i++) {
                String cell = cols[i].replace("\"", "\"\"");
                sb.append("\"").append(cell).append("\"").append(i < 2 ? "," : "");
            }
            for (int i = cols.length; i < 3; i++) {
                sb.append("\"\"\"\"").append(i < 2 ? "," : "");
            }
            sb.append("\n");
        }
        File outFile = new File(getExportsDir(ctx), fileName);
        try (FileOutputStream fos = new FileOutputStream(outFile)) {
            fos.write(sb.toString().getBytes(java.nio.charset.StandardCharsets.UTF_8));
        }
        copyToPublicDownloads(ctx, outFile, fileName, "text/csv");
        return outFile;
    }

    /**
     * Renders every page of an imported PDF file into crisp Bitmaps using native PdfRenderer.
     */
    public static java.util.List<Bitmap> renderPdfPagesFromUri(Context ctx, Uri uri) {
        java.util.List<Bitmap> list = new java.util.ArrayList<>();
        try (ParcelFileDescriptor pfd = ctx.getContentResolver().openFileDescriptor(uri, "r")) {
            if (pfd == null) return list;
            try (android.graphics.pdf.PdfRenderer renderer = new android.graphics.pdf.PdfRenderer(pfd)) {
                int count = Math.min(30, renderer.getPageCount());
                for (int i = 0; i < count; i++) {
                    try (android.graphics.pdf.PdfRenderer.Page page = renderer.openPage(i)) {
                        int targetW = Math.min(1600, Math.max(800, page.getWidth() * 2));
                        int targetH = Math.round(targetW * ((float) page.getHeight() / Math.max(1, page.getWidth())));
                        Bitmap bmp = Bitmap.createBitmap(targetW, targetH, Bitmap.Config.ARGB_8888);
                        Canvas c = new Canvas(bmp);
                        c.drawColor(android.graphics.Color.WHITE);
                        page.render(bmp, null, null, android.graphics.pdf.PdfRenderer.Page.RENDER_MODE_FOR_DISPLAY);
                        list.add(bmp);
                    }
                }
            }
        } catch (Exception ignored) {}
        return list;
    }

    /**
     * Exports scanned pages as an interactive PPT-style Presentation Slide Deck (.html).
     */
    public static File exportToPptHtml(Context ctx, String title, List<Bitmap> pages, String fileName) throws Exception {
        String safeTitle = (title == null || title.isEmpty()) ? "camlab Presentation" : title;
        StringBuilder slides = new StringBuilder();
        for (int i = 0; i < pages.size(); i++) {
            java.io.ByteArrayOutputStream baos = new java.io.ByteArrayOutputStream();
            pages.get(i).compress(Bitmap.CompressFormat.JPEG, 85, baos);
            String b64 = android.util.Base64.encodeToString(baos.toByteArray(), android.util.Base64.NO_WRAP);
            slides.append("<section style='min-height:92vh;margin:20px auto;max-width:960px;background:#fff;border-radius:12px;padding:18px;box-shadow:0 8px 24px rgba(0,0,0,0.2);text-align:center;'>")
                  .append("<div style='font-size:13px;color:#00896C;font-weight:700;margin-bottom:8px;'>Slide ").append(i + 1).append(" / ").append(pages.size()).append("</div>")
                  .append("<img src='data:image/jpeg;base64,").append(b64).append("' style='max-width:100%;max-height:78vh;border-radius:6px;'/>")
                  .append("</section>");
        }
        String html = "<!DOCTYPE html><html><head><meta charset='utf-8'><title>" + safeTitle + "</title></head>"
                + "<body style='margin:0;padding:16px;background:#0F172A;font-family:sans-serif;'>"
                + "<h2 style='color:#fff;text-align:center;'>📽️ " + safeTitle + " (camlab PPT Slides)</h2>"
                + slides + "</body></html>";

        File outFile = new File(getExportsDir(ctx), fileName);
        try (FileOutputStream fos = new FileOutputStream(outFile)) {
            fos.write(html.getBytes(java.nio.charset.StandardCharsets.UTF_8));
        }
        copyToPublicDownloads(ctx, outFile, fileName, "text/html");
        return outFile;
    }

    /**
     * Module 8: Multi-page UTF-8 Text / HTML -> A4 PDF converter using Android PdfDocument + StaticLayout.
     * Supports Bengali + English text cleanly across unlimited A4 pages.
     */
    public static File exportTextToPdf(Context ctx, String title, String bodyText, String fileName) throws Exception {
        String safeTitle = (title == null || title.trim().isEmpty()) ? "camlab ডকুমেন্ট" : title.trim();
        String rawBody = bodyText == null ? "" : bodyText.trim();
        if (rawBody.contains("<") && rawBody.contains(">") && rawBody.matches("(?s).*<[a-zA-Z][^>]*>.*")) {
            rawBody = Html.fromHtml(rawBody, Html.FROM_HTML_MODE_LEGACY).toString().trim();
        }
        if (rawBody.isEmpty()) {
            rawBody = "(কোনো টেক্সট নেই)";
        }

        final int pageW = 595; // A4 width in PostScript pt (72 dpi)
        final int pageH = 842; // A4 height in PostScript pt
        final float marginX = 42f;
        final float marginTop = 44f;
        final float marginBottom = 46f;
        final int textWidth = Math.round(pageW - marginX * 2f);

        TextPaint titlePaint = new TextPaint(Paint.ANTI_ALIAS_FLAG);
        titlePaint.setColor(Color.parseColor("#00896C"));
        titlePaint.setTextSize(17f);
        titlePaint.setTypeface(Typeface.create(Typeface.DEFAULT, Typeface.BOLD));

        Paint dividerPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
        dividerPaint.setColor(Color.parseColor("#CBD5E1"));
        dividerPaint.setStrokeWidth(1.2f);

        TextPaint bodyPaint = new TextPaint(Paint.ANTI_ALIAS_FLAG);
        bodyPaint.setColor(Color.parseColor("#0F172A"));
        bodyPaint.setTextSize(11.5f);

        Paint footerPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
        footerPaint.setColor(Color.parseColor("#64748B"));
        footerPaint.setTextSize(9f);
        footerPaint.setTextAlign(Paint.Align.RIGHT);

        StaticLayout titleLayout = StaticLayout.Builder
                .obtain(safeTitle, 0, safeTitle.length(), titlePaint, textWidth)
                .setAlignment(Layout.Alignment.ALIGN_NORMAL)
                .setLineSpacing(2f, 1.15f)
                .build();

        StaticLayout bodyLayout = StaticLayout.Builder
                .obtain(rawBody, 0, rawBody.length(), bodyPaint, textWidth)
                .setAlignment(Layout.Alignment.ALIGN_NORMAL)
                .setLineSpacing(4f, 1.25f)
                .build();

        PdfDocument pdf = new PdfDocument();
        int totalLines = bodyLayout.getLineCount();
        int lineIdx = 0;
        int pageNum = 1;

        while (lineIdx < totalLines || pageNum == 1) {
            PdfDocument.PageInfo info = new PdfDocument.PageInfo.Builder(pageW, pageH, pageNum).create();
            PdfDocument.Page page = pdf.startPage(info);
            Canvas c = page.getCanvas();
            c.drawColor(Color.WHITE);

            float contentTop = marginTop;
            if (pageNum == 1) {
                c.save();
                c.translate(marginX, contentTop);
                titleLayout.draw(c);
                c.restore();
                contentTop += titleLayout.getHeight() + 8f;
                c.drawLine(marginX, contentTop, pageW - marginX, contentTop, dividerPaint);
                contentTop += 14f;
            }

            float availH = (pageH - marginBottom) - contentTop;
            if (lineIdx < totalLines) {
                int startY = bodyLayout.getLineTop(lineIdx);
                int endLine = lineIdx;
                while (endLine < totalLines) {
                    int lineBottom = bodyLayout.getLineBottom(endLine);
                    if (endLine > lineIdx && (lineBottom - startY) > availH) {
                        break;
                    }
                    endLine++;
                }
                int endY = bodyLayout.getLineBottom(Math.max(lineIdx, endLine - 1));

                c.save();
                c.translate(marginX, contentTop - startY);
                c.clipRect(0, startY, textWidth, endY);
                bodyLayout.draw(c);
                c.restore();

                lineIdx = endLine;
            }

            c.drawText("camlab  •  Page " + pageNum, pageW - marginX, pageH - 20f, footerPaint);
            pdf.finishPage(page);
            pageNum++;
            if (lineIdx >= totalLines) break;
        }

        String safeName = (fileName == null || fileName.trim().isEmpty())
                ? ("camlab_Text_" + System.currentTimeMillis() + ".pdf")
                : (fileName.endsWith(".pdf") ? fileName : fileName + ".pdf");
        File outFile = new File(getExportsDir(ctx), safeName);
        try (FileOutputStream fos = new FileOutputStream(outFile)) {
            pdf.writeTo(fos);
        }
        pdf.close();

        copyToPublicDownloads(ctx, outFile, safeName, "application/pdf");
        return outFile;
    }

    public static File saveBitmapImage(Context ctx, Bitmap bmp, String fileName, Bitmap.CompressFormat fmt) throws Exception {
        File outFile = new File(getExportsDir(ctx), fileName);
        try (FileOutputStream fos = new FileOutputStream(outFile)) {
            bmp.compress(fmt, fmt == Bitmap.CompressFormat.PNG ? 100 : 95, fos);
        }
        String mime = fmt == Bitmap.CompressFormat.PNG ? "image/png" : "image/jpeg";
        copyToPublicDownloads(ctx, outFile, fileName, mime);
        return outFile;
    }

    private static void copyToPublicDownloads(Context ctx, File srcFile, String fileName, String mimeType) {
        try {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                ContentValues cv = new ContentValues();
                cv.put(MediaStore.MediaColumns.DISPLAY_NAME, fileName);
                cv.put(MediaStore.MediaColumns.MIME_TYPE, mimeType);
                cv.put(MediaStore.MediaColumns.RELATIVE_PATH, Environment.DIRECTORY_DOWNLOADS + "/camlab");
                cv.put(MediaStore.MediaColumns.IS_PENDING, 1);
                android.content.ContentResolver resolver = ctx.getContentResolver();
                Uri uri = resolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, cv);
                if (uri != null) {
                    boolean complete = false;
                    try {
                        try (OutputStream os = resolver.openOutputStream(uri);
                             FileInputStream fis = new FileInputStream(srcFile)) {
                            if (os == null) throw new java.io.IOException("Downloads stream unavailable");
                            byte[] buf = new byte[8192];
                            int len;
                            while ((len = fis.read(buf)) > 0) os.write(buf, 0, len);
                        }
                        ContentValues ready = new ContentValues();
                        ready.put(MediaStore.MediaColumns.IS_PENDING, 0);
                        complete = resolver.update(uri, ready, null, null) > 0;
                    } finally {
                        if (!complete) resolver.delete(uri, null, null);
                    }
                }
            } else {
                File dlDir = new File(Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS), "camlab");
                if (!dlDir.exists()) dlDir.mkdirs();
                File pubFile = new File(dlDir, fileName);
                try (FileOutputStream fos = new FileOutputStream(pubFile);
                     FileInputStream fis = new FileInputStream(srcFile)) {
                    byte[] buf = new byte[8192];
                    int len;
                    while ((len = fis.read(buf)) > 0) fos.write(buf, 0, len);
                }
            }
        } catch (Exception ignored) {}
    }

    /**
     * Launch native Android Print Dialog directly from a Bitmap using PrintManager with custom sheet size.
     */
    public static void printBitmap(Activity activity, Bitmap sheetBmp, String jobName, boolean isA4) {
        printBitmap(activity, sheetBmp, jobName, isA4 ? 210f : 152.4f, isA4 ? 297f : 101.6f);
    }

    public static void printBitmap(Activity activity, Bitmap sheetBmp, String jobName, float sheetMmW, float sheetMmH) {
        PrintManager pm = (PrintManager) activity.getSystemService(Context.PRINT_SERVICE);
        if (pm == null || sheetBmp == null) return;

        final int pw = Math.max(72, Math.round((Math.max(40f, sheetMmW) / 25.4f) * 72f));
        final int ph = Math.max(72, Math.round((Math.max(40f, sheetMmH) / 25.4f) * 72f));
        boolean landscape = sheetMmW > sheetMmH;
        int wMils = Math.max(1500, Math.round((sheetMmW / 25.4f) * 1000f));
        int hMils = Math.max(1500, Math.round((sheetMmH / 25.4f) * 1000f));
        PrintAttributes.MediaSize baseMedia = new PrintAttributes.MediaSize(
                "camlab_sheet_" + wMils + "x" + hMils,
                Math.round(sheetMmW) + "x" + Math.round(sheetMmH) + "mm",
                Math.min(wMils, hMils),
                Math.max(wMils, hMils)
        );
        PrintAttributes.MediaSize media = landscape ? baseMedia.asLandscape() : baseMedia.asPortrait();

        pm.print(jobName, new PrintDocumentAdapter() {
            @Override
            public void onLayout(PrintAttributes oldAttrs, PrintAttributes newAttrs, CancellationSignal cancelSignal, LayoutResultCallback cb, Bundle extras) {
                if (cancelSignal.isCanceled()) {
                    cb.onLayoutCancelled();
                    return;
                }
                PrintDocumentInfo info = new PrintDocumentInfo.Builder(jobName + ".pdf")
                        .setContentType(PrintDocumentInfo.CONTENT_TYPE_PHOTO)
                        .setPageCount(1)
                        .build();
                cb.onLayoutFinished(info, true);
            }

            @Override
            public void onWrite(PageRange[] pages, ParcelFileDescriptor dest, CancellationSignal cancelSignal, WriteResultCallback cb) {
                try {
                    PdfDocument doc = new PdfDocument();
                    PdfDocument.Page page = doc.startPage(new PdfDocument.PageInfo.Builder(pw, ph, 1).create());
                    Canvas c = page.getCanvas();
                    float s = Math.min((float) pw / sheetBmp.getWidth(), (float) ph / sheetBmp.getHeight());
                    float dw = sheetBmp.getWidth() * s;
                    float dh = sheetBmp.getHeight() * s;
                    c.drawBitmap(sheetBmp, null, new RectF((pw - dw) * 0.5f, (ph - dh) * 0.5f, (pw + dw) * 0.5f, (ph + dh) * 0.5f),
                            new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG));
                    doc.finishPage(page);
                    FileOutputStream out = new FileOutputStream(dest.getFileDescriptor());
                    doc.writeTo(out);
                    out.flush();
                    doc.close();
                    cb.onWriteFinished(new PageRange[]{PageRange.ALL_PAGES});
                } catch (Exception e) {
                    cb.onWriteFailed(e.getMessage());
                }
            }
        }, new PrintAttributes.Builder().setMediaSize(media).build());
    }

    static File savePassportPdf(Context ctx, Bitmap photo, PassportSheetLayout layout,
                                boolean rotate, String name) throws IOException {
        File out = new File(getExportsDir(ctx), name);
        try (OutputStream stream = new FileOutputStream(out)) {
            PassportSheetRenderer.writePdf(stream, photo, layout, rotate);
        } catch (IOException | RuntimeException e) {
            out.delete();
            throw e;
        }
        copyToPublicDownloads(ctx, out, name, "application/pdf");
        return out;
    }

    static File saveIdCardPdf(Context ctx, Bitmap front, Bitmap back, int mode, String name)
            throws IOException {
        File out = new File(getExportsDir(ctx), name);
        try (OutputStream stream = new FileOutputStream(out)) {
            IdCardSheetRenderer.writePdf(stream, front, back, mode);
        } catch (IOException | RuntimeException e) {
            out.delete();
            throw e;
        }
        copyToPublicDownloads(ctx, out, name, "application/pdf");
        return out;
    }

    static void printIdCard(Activity activity, Bitmap front, Bitmap back, int mode) {
        printPhysicalSheet(activity, "Cam Lab ID Card", IdCardSheetLayout.A4_WIDTH_MM,
                IdCardSheetLayout.A4_HEIGHT_MM, out -> IdCardSheetRenderer.writePdf(out, front, back, mode));
    }

    private interface PhysicalSheet {
        void write(OutputStream out) throws IOException;
    }

    static void printPassport(Activity activity, Bitmap photo, PassportSheetLayout layout, boolean rotate) {
        printPhysicalSheet(activity, "Cam Lab ID Photo", layout.pageW, layout.pageH,
                out -> PassportSheetRenderer.writePdf(out, photo, layout, rotate));
    }

    private static void printPhysicalSheet(Activity activity, String title, float pageW, float pageH,
                                           PhysicalSheet renderer) {
        PrintManager pm = (PrintManager) activity.getSystemService(Context.PRINT_SERVICE);
        if (pm == null) throw new IllegalStateException("Print service unavailable");
        boolean landscape = pageW > pageH;
        int w = Math.round(pageW / 25.4f * 1000);
        int h = Math.round(pageH / 25.4f * 1000);
        boolean a4 = Math.abs(Math.min(pageW, pageH) - 210) < .02f
                && Math.abs(Math.max(pageW, pageH) - 297) < .02f;
        PrintAttributes.MediaSize base = a4 ? PrintAttributes.MediaSize.ISO_A4
                : new PrintAttributes.MediaSize("camlab_photo_" + w + "_" + h,
                        w + " × " + h + " mil", Math.min(w, h), Math.max(w, h));
        PrintAttributes.MediaSize media = landscape ? base.asLandscape() : base.asPortrait();
        pm.print(title, new PrintDocumentAdapter() {
            @Override
            public void onLayout(PrintAttributes prev, PrintAttributes next, CancellationSignal cancel,
                                 LayoutResultCallback cb, Bundle extras) {
                if (cancel.isCanceled()) { cb.onLayoutCancelled(); return; }
                PrintAttributes.MediaSize chosen = next.getMediaSize();
                if (chosen != null && (Math.abs(chosen.getWidthMils() - w) > 30
                        || Math.abs(chosen.getHeightMils() - h) > 30)) {
                    cb.onLayoutFailed("Select the matching paper size and orientation, or save the PDF.");
                    return;
                }
                cb.onLayoutFinished(new PrintDocumentInfo.Builder(title + ".pdf")
                        .setContentType(PrintDocumentInfo.CONTENT_TYPE_PHOTO).setPageCount(1).build(), true);
            }

            @Override
            public void onWrite(PageRange[] pages, ParcelFileDescriptor dest, CancellationSignal cancel,
                                WriteResultCallback cb) {
                if (cancel.isCanceled()) { cb.onWriteCancelled(); return; }
                boolean include = false;
                for (PageRange range : pages) if (range.getStart() == 0) include = true;
                if (!include) { cb.onWriteFinished(new PageRange[0]); return; }
                try (OutputStream out = new ParcelFileDescriptor.AutoCloseOutputStream(dest)) {
                    renderer.write(out);
                } catch (Exception e) {
                    if (cancel.isCanceled()) cb.onWriteCancelled();
                    else cb.onWriteFailed(e.getMessage());
                    return;
                }
                if (cancel.isCanceled()) cb.onWriteCancelled();
                else cb.onWriteFinished(new PageRange[]{new PageRange(0, 0)});
            }
        }, new PrintAttributes.Builder().setMediaSize(media)
                .setMinMargins(PrintAttributes.Margins.NO_MARGINS).build());
    }

    public static void shareFile(Context ctx, File file, String mimeType) {
        Uri uri = FileProvider.getUriForFile(ctx, ctx.getPackageName() + ".fileprovider", file);
        Intent intent = new Intent(Intent.ACTION_SEND);
        intent.setType(mimeType);
        intent.putExtra(Intent.EXTRA_STREAM, uri);
        intent.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        ctx.startActivity(Intent.createChooser(intent, "শেয়ার / ওপেন করুন"));
    }
}
