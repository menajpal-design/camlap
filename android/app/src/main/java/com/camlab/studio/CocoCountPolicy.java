package com.camlab.studio;

import java.io.IOException;
import java.io.InputStream;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.ArrayList;
import java.util.List;

/** Bounded input and output policy for the one supported SSD-MobileNet V1 checkpoint. */
final class CocoCountPolicy {
    static final int MODEL_BYTES = 29_461_455, MAX_SIDE = 640, MAX_HITS = 100;
    static final String MODEL_SHA256 = "b8fba5e404077d4048d27fcd1667e85e27e192eb9bf51e696c46a3acd7d21058";
    static final float DEFAULT_SCORE = .50f;
    private static final int[] IDS = {17, 18, 1, 2, 3, 44, 47, 62, 75};
    private static final String[] LABELS = {"বিড়াল", "কুকুর", "মানুষ", "সাইকেল", "গাড়ি", "বোতল", "কাপ", "চেয়ার", "রিমোট কন্ট্রোল"};

    private CocoCountPolicy() {}

    static String[] categories() { return LABELS.clone(); }
    static int categoryId(int index) { return IDS[index]; }

    static byte[] verify(InputStream stream, boolean retain) throws IOException {
        if (stream == null) throw new IOException("Cannot open selected model");
        try {
            MessageDigest digest = MessageDigest.getInstance("SHA-256");
            byte[] model = retain ? new byte[MODEL_BYTES] : null;
            byte[] cache = retain ? model : new byte[65536];
            int offset = 0;
            while (offset < MODEL_BYTES) {
                int start = retain ? offset : 0;
                int read = stream.read(cache, start, Math.min(retain ? 65536 : cache.length, MODEL_BYTES - offset));
                if (read <= 0) throw new IOException("Unsupported model length");
                digest.update(cache, start, read);
                offset += read;
            }
            if (stream.read() != -1) throw new IOException("Unsupported model length");
            StringBuilder hex = new StringBuilder();
            for (byte value : digest.digest()) {
                hex.append(Character.forDigit((value >>> 4) & 15, 16)).append(Character.forDigit(value & 15, 16));
            }
            if (!MODEL_SHA256.contentEquals(hex)) throw new IOException("Unsupported model fingerprint");
            return model;
        } catch (NoSuchAlgorithmException ex) {
            throw new IOException("SHA-256 unavailable", ex);
        }
    }

    static void validateInput(int width, int height, int rgbBytes, int category, float minScore) {
        boolean supported = false;
        for (int id : IDS) if (id == category) supported = true;
        if (!supported || width < 1 || height < 1 || width > MAX_SIDE || height > MAX_SIDE
                || rgbBytes != width * height * 3 || !Float.isFinite(minScore)
                || minScore < .30f || minScore > .90f) throw new IllegalArgumentException("Unsupported count input");
    }

    static int compositeWhite(int component, int alpha) {
        return (component * alpha + 255 * (255 - alpha) + 127) / 255;
    }

    static final class Hit {
        final float x, y;
        Hit(float x, float y) { this.x = x; this.y = y; }
    }

    static List<Hit> hits(float count, float[] boxes, float[] scores, float[] classes,
                          int category, float minScore) throws IOException {
        if (!Float.isFinite(count) || count < 0 || count > MAX_HITS || (int) count != count
                || boxes.length < count * 4 || scores.length < count || classes.length < count)
            throw new IOException("Unexpected model output");
        List<Hit> hits = new ArrayList<>();
        for (int i = 0; i < (int) count; i++) {
            float score = scores[i], y1 = boxes[i*4], x1 = boxes[i*4+1], y2 = boxes[i*4+2], x2 = boxes[i*4+3];
            if (classes[i] != category || !Float.isFinite(score) || score < minScore || score > 1
                    || !Float.isFinite(x1) || !Float.isFinite(x2) || !Float.isFinite(y1) || !Float.isFinite(y2)) continue;
            x1 = clamp(x1); x2 = clamp(x2); y1 = clamp(y1); y2 = clamp(y2);
            if (x2 > x1 && y2 > y1) hits.add(new Hit((x1+x2)*.5f, (y1+y2)*.5f));
        }
        return hits;
    }

    private static float clamp(float v) { return Math.max(0, Math.min(1, v)); }
}
