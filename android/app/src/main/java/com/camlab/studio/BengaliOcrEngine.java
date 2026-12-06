package com.camlab.studio;

import android.content.Context;
import android.graphics.Bitmap;

import com.googlecode.tesseract.android.TessBaseAPI;

import java.io.File;
import java.io.FileOutputStream;
import java.io.InputStream;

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
}
