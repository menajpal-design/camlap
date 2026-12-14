package com.camlab.studio;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Rect;

import com.googlecode.tesseract.android.TessBaseAPI;
import com.googlecode.tesseract.android.ResultIterator;

import java.io.File;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.IOException;
import java.util.ArrayList;
import java.util.List;

/**
 * Offline Bengali + English LSTM Neural OCR Engine for camlab (Android).
 * Extracts bundled tessdata/ben.traineddata & tessdata/eng.traineddata once to internal filesDir
 * and runs Tesseract 5 (ben+eng) completely offline.
 */
public final class BengaliOcrEngine {

    private static final Object OCR_LOCK = new Object();
    private static volatile TessBaseAPI tessApi = null;
    private static volatile boolean initAttempted = false;
    private static volatile boolean ready = false;
    private static volatile boolean bilingualReady = false;

    private BengaliOcrEngine() {}

    private static boolean extractTrainedData(Context ctx, File tessDir, String fileName) {
        try {
            File out = new File(tessDir, fileName);
            if (out.exists() && out.length() > 100_000L) return true;
            File tmp = new File(tessDir, fileName + ".tmp");
            try (InputStream is = ctx.getAssets().open("tessdata/" + fileName);
                 FileOutputStream fos = new FileOutputStream(tmp)) {
                byte[] buf = new byte[65536];
                int n;
                while ((n = is.read(buf)) > 0) fos.write(buf, 0, n);
            }
            if (out.exists()) out.delete();
            return tmp.renameTo(out);
        } catch (Throwable t) {
            return false;
        }
    }

    private static boolean ensureInitialized(Context ctx) {
        if (ready && tessApi != null) return true;
        if (ctx == null || initAttempted) return false;
        synchronized (OCR_LOCK) {
            if (ready && tessApi != null) return true;
            if (initAttempted) return false;
            initAttempted = true;
            try {
                File dataRoot = new File(ctx.getFilesDir(), "camlab_ocr");
                File tessDir = new File(dataRoot, "tessdata");
                if (!tessDir.exists()) tessDir.mkdirs();

                boolean hasBen = extractTrainedData(ctx, tessDir, "ben.traineddata");
                boolean hasEng = extractTrainedData(ctx, tessDir, "eng.traineddata");
                if (!hasBen && !hasEng) return false;

                String lang = (hasBen && hasEng) ? "ben+eng" : (hasBen ? "ben" : "eng");
                TessBaseAPI api = new TessBaseAPI();
                boolean ok = api.init(dataRoot.getAbsolutePath(), lang);
                if (!ok) {
                    api.recycle();
                    return false;
                }
                api.setPageSegMode(TessBaseAPI.PageSegMode.PSM_AUTO);
                tessApi = api;
                bilingualReady = hasBen && hasEng;
                ready = true;
                return true;
            } catch (Throwable t) {
                ready = false;
                return false;
            }
        }
    }

    /**
     * Recognizes Bengali + English text offline from any Bitmap.
     * Returns empty string if Tesseract traineddata is unavailable (caller falls back to ML Kit).
     */
    public static String recognize(Context ctx, Bitmap src) {
        if (src == null || ctx == null) return "";
        if (!ensureInitialized(ctx)) return "";

        synchronized (OCR_LOCK) {
            if (!ready || tessApi == null) return "";
            Bitmap work = null;
            try {
                // Upscale small images slightly or cap huge images for clean LSTM OCR speed
                int w = src.getWidth(), h = src.getHeight();
                float sc = Math.min(1.0f, 1800f / Math.max(w, h));
                if (sc < 0.99f) {
                    work = Bitmap.createScaledBitmap(src, Math.max(64, Math.round(w * sc)), Math.max(64, Math.round(h * sc)), true);
                } else if (src.getConfig() != Bitmap.Config.ARGB_8888) {
                    work = src.copy(Bitmap.Config.ARGB_8888, false);
                } else {
                    work = src;
                }
                tessApi.setImage(work);
                String text = tessApi.getUTF8Text();
                tessApi.clear();
                return text != null ? text.trim() : "";
            } catch (Throwable t) {
                return "";
            } finally {
                if (work != null && work != src) work.recycle();
            }
        }
    }

    /** Local Bengali/English lines with bounds normalized to the source image. */
    static List<SearchableScanPdf.Line> recognizeLines(Context ctx, Bitmap src) throws IOException {
        return recognizeStructure(ctx, src, null);
    }

    static List<List<String>> recognizeParagraphs(Context ctx, Bitmap src) throws IOException {
        List<List<String>> paragraphs = new ArrayList<>();
        recognizeStructure(ctx, src, paragraphs);
        return paragraphs;
    }

    private static List<SearchableScanPdf.Line> recognizeStructure(
            Context ctx, Bitmap src, List<List<String>> paragraphs) throws IOException {
        if (src == null || src.isRecycled() || ctx == null) throw new IOException("Missing scan or OCR context");
        if (!ensureInitialized(ctx) || !bilingualReady) {
            throw new IOException("Offline Bengali and English OCR models are missing");
        }
        synchronized (OCR_LOCK) {
            Bitmap work = src;
            ResultIterator it = null;
            try {
                int w = src.getWidth(), h = src.getHeight();
                float scale = Math.min(1f, 2200f / Math.max(w, h));
                if (scale < 1f) {
                    work = Bitmap.createScaledBitmap(src, Math.max(1, Math.round(w * scale)),
                            Math.max(1, Math.round(h * scale)), true);
                }
                if (work.getConfig() != Bitmap.Config.ARGB_8888) {
                    Bitmap copy = work.copy(Bitmap.Config.ARGB_8888, false);
                    if (work != src) work.recycle();
                    work = copy;
                }
                if (work == null) throw new IOException("Cannot prepare scan bitmap for OCR");
                tessApi.setImage(work);
                String plain = tessApi.getUTF8Text(); // Performs recognition before requesting bounds.
                List<SearchableScanPdf.Line> result = new ArrayList<>();
                if (plain == null || plain.trim().isEmpty()) return result;
                it = tessApi.getResultIterator();
                if (it == null) throw new IOException("OCR did not return line coordinates");
                int level = TessBaseAPI.PageIteratorLevel.RIL_TEXTLINE;
                it.begin();
                List<String> paragraph = null;
                boolean newParagraph = true;
                do {
                    if (paragraphs != null &&
                            it.isAtBeginningOf(TessBaseAPI.PageIteratorLevel.RIL_PARA)) newParagraph = true;
                    String text = it.getUTF8Text(level);
                    if (paragraphs != null) {
                        if (text == null || text.trim().isEmpty()) continue;
                        if (newParagraph) {
                            paragraph = new ArrayList<>();
                            paragraphs.add(paragraph);
                            newParagraph = false;
                        }
                        for (String line : text.split("\\r\\n|\\r|\\n")) {
                            if (!line.trim().isEmpty()) paragraph.add(line.trim());
                        }
                        continue;
                    }
                    Rect box = it.getBoundingRect(level);
                    if (text == null || text.trim().isEmpty() || box == null) continue;
                    int imageW = work.getWidth(), imageH = work.getHeight();
                    float l = (float) Math.max(0, box.left) / imageW;
                    float t = (float) Math.max(0, box.top) / imageH;
                    float r = (float) Math.min(imageW, box.right) / imageW;
                    float b = (float) Math.min(imageH, box.bottom) / imageH;
                    if (l < r && t < b)
                        result.add(new SearchableScanPdf.Line(text.trim(), l, t, r, b));
                } while (it.next(level));
                return result;
            } catch (RuntimeException | LinkageError ex) {
                throw new IOException("Offline OCR could not read this page", ex);
            } finally {
                try {
                    if (it != null) it.delete();
                } finally {
                    try {
                        tessApi.clear();
                    } finally {
                        if (work != null && work != src) work.recycle();
                    }
                }
            }
        }
    }
}
