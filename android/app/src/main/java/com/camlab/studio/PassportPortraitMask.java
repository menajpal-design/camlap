package com.camlab.studio;

/** Conservative guard and alpha-only composite for the passport background workflow. */
final class PassportPortraitMask {
    static final long MAX_MASK_PIXELS = 1_000_000L;
    private PassportPortraitMask() {}

    static boolean maskSize(int w, int h) {
        return w >= 8 && h >= 8 && (long) w * h <= MAX_MASK_PIXELS;
    }

    static boolean usable(float[] mask, int w, int h, int faceCount,
                          float centerX, float crown, float chin, float faceWidth) {
        if (faceCount != 1 || !maskSize(w, h) || mask.length != (long) w * h
                || !Float.isFinite(centerX) || !Float.isFinite(crown) || !Float.isFinite(chin)
                || !Float.isFinite(faceWidth) || crown < 0 || chin > 1 || chin - crown < .08f
                || faceWidth < .05f || faceWidth > .85f) return false;
        int core = 0, background = 0;
        for (float confidence : mask) {
            if (!(confidence >= 0 && confidence <= 1)) return false;
            if (confidence >= .80f) core++;
            if (confidence <= .25f) background++;
        }
        if (core < .08f * mask.length || background < .08f * mask.length
                || core + background < .65f * mask.length) return false;
        float head = chin - crown;
        // Check a face interior grid and the visible center neckline/chest. Do not repair a bad mask
        // by guessing and painting opaque ellipses over face or clothing.
        for (int row = 0; row < 3; row++) {
            for (int col = -1; col <= 1; col++) {
                if (!confident(mask, w, h, centerX + col * faceWidth * .13f,
                        crown + head * (.42f + row * .15f))) return false;
            }
        }
        float chest = chin + head * .20f;
        if (chest < .98f) for (int col = -1; col <= 1; col++) {
            if (!confident(mask, w, h, centerX + col * faceWidth * .20f, chest)) return false;
        }
        return true;
    }

    private static boolean confident(float[] mask, int w, int h, float x, float y) {
        return x >= 0 && x <= 1 && y >= 0 && y <= 1 && sample(mask, w, h, x, y) >= .84f;
    }

    static float sample(float[] mask, int w, int h, float x, float y) {
        float fx = Math.max(0, Math.min(w - 1, x * w - .5f));
        float fy = Math.max(0, Math.min(h - 1, y * h - .5f));
        int x0 = (int) fx, y0 = (int) fy;
        int x1 = Math.min(x0 + 1, w - 1), y1 = Math.min(y0 + 1, h - 1);
        float dx = fx - x0, dy = fy - y0;
        return (mask[y0 * w + x0] * (1 - dx) + mask[y0 * w + x1] * dx) * (1 - dy)
                + (mask[y1 * w + x0] * (1 - dx) + mask[y1 * w + x1] * dx) * dy;
    }

    /** Only alpha changes, and the existing pixel alpha is never increased. */
    static int withMask(int argb, float confidence) {
        if (confidence >= .80f) return argb;
        if (confidence <= .25f) return 0;
        float f = (confidence - .25f) / .55f;
        int alpha = Math.round((argb >>> 24) * f * f * (3f - 2f * f));
        return alpha == 0 ? 0 : (alpha << 24) | (argb & 0x00ffffff);
    }
}
