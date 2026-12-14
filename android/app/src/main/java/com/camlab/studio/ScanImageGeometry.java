package com.camlab.studio;

/** Common decode and EXIF geometry for ordinary scans and full-resolution exports. */
final class ScanImageGeometry {
    private ScanImageGeometry() {}

    static int normalize(int orientation) {
        return orientation >= 1 && orientation <= 8 ? orientation : 1;
    }

    static int sampleSize(int width, int height, int limit) {
        if (width <= 0 || height <= 0 || limit <= 0) throw new IllegalArgumentException("Invalid image limits");
        int sample = 1;
        while (sample < (1 << 30)) {
            long w = (width + (long) sample - 1) / sample;
            long h = (height + (long) sample - 1) / sample;
            if (Math.max(w, h) <= 2L * limit && w * h <= 12_500_000L) break;
            sample *= 2;
        }
        return sample;
    }

    static int[] resized(int width, int height, int limit) {
        float factor = Math.min(1f, (float) limit / Math.max(width, height));
        return new int[]{Math.max(1, Math.round(width * factor)), Math.max(1, Math.round(height * factor))};
    }

    /** EXIF rotation/reflection A,B,C,D before translation to bounding-box origin. */
    static int[] matrix(int orientation) {
        switch (orientation) {
            case 1: return new int[]{1, 0, 0, 1};
            case 2: return new int[]{-1, 0, 0, 1};
            case 3: return new int[]{-1, 0, 0, -1};
            case 4: return new int[]{1, 0, 0, -1};
            case 5: return new int[]{0, 1, 1, 0};
            case 6: return new int[]{0, -1, 1, 0};
            case 7: return new int[]{0, -1, -1, 0};
            case 8: return new int[]{0, 1, -1, 0};
            default: throw new IllegalArgumentException("Unsupported EXIF orientation");
        }
    }

    static boolean swapsAxes(int orientation) {
        return orientation >= 5 && orientation <= 8;
    }
}
