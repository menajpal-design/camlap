package com.camlab.studio;

import java.io.IOException;
import java.util.function.BooleanSupplier;

/** Bounds and row processing for a fresh White paper JPEG, not arbitrary edit replay. */
final class HdWhitePaperPolicy {
    static final long MAX_PIXELS = 12_500_000L;
    static final int MAX_EDGE = 5_000;
    private static final long OVERHEAD = 8L * 1024L * 1024L;

    enum Availability {
        READY, SOURCE_MISSING, BOOK, AUTO_CROPPED, EDITED, JPEG_ONLY, DIMENSIONS, MEMORY
    }

    private HdWhitePaperPolicy() {}

    static Availability availability(boolean hasSource, boolean book, boolean autoCropped,
                                     boolean edited, String mime, int width, int height) {
        if (!hasSource) return Availability.SOURCE_MISSING;
        if (book) return Availability.BOOK;
        if (autoCropped) return Availability.AUTO_CROPPED;
        if (edited) return Availability.EDITED;
        if (!"image/jpeg".equals(mime)) return Availability.JPEG_ONLY;
        if (width <= 0 || height <= 0 || Math.max(width, height) > MAX_EDGE
                || (long) width * height > MAX_PIXELS) return Availability.DIMENSIONS;
        return Availability.READY;
    }

    /** The quarter-turn path temporarily owns two complete ARGB_8888 buffers. */
    static long workingBytes(int width, int height, int orientation) {
        if (width <= 0 || height <= 0 || Math.max(width, height) > MAX_EDGE
                || (long) width * height > MAX_PIXELS || orientation < 1 || orientation > 8)
            return Long.MAX_VALUE;
        return (long) width * height * (orientation == 1 ? 4L : 8L) + OVERHEAD;
    }

    static int outputWidth(int width, int height, int orientation) {
        return orientation >= 5 && orientation <= 8 ? height : width;
    }

    static int outputHeight(int width, int height, int orientation) {
        return orientation >= 5 && orientation <= 8 ? width : height;
    }

    /** EXIF rotation/reflection A,B,C,D before translation to bounding-box origin. */
    static int[] orientationMatrix(int orientation) {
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

    interface Pixels {
        void readRow(int y, int[] row);
        void writeRow(int y, int[] row);
    }

    /** Apply the same measured-paper algorithm to a mutable image using one scan line. */
    static void whitenRows(int width, int height, int[] sample, int sampleW, int sampleH,
                           Pixels pixels, BooleanSupplier current) throws IOException {
        if (workingBytes(width, height, 1) == Long.MAX_VALUE
                || sampleW < 1 || sampleH < 1 || Math.max(sampleW, sampleH) > 680
                || (long) sampleW * sampleH != sample.length) throw new IOException("Invalid scan dimensions");
        if (!current.getAsBoolean()) throw new IOException("Export stopped");
        DocumentWhitening filter = DocumentWhitening.estimate(sample, sampleW, sampleH);
        int[] row = new int[width];
        for (int y = 0; y < height; y++) {
            if ((y & 31) == 0 && !current.getAsBoolean()) throw new IOException("Export stopped");
            pixels.readRow(y, row);
            filter.applyRow(row, y, height, false);
            pixels.writeRow(y, row);
        }
        if (!current.getAsBoolean()) throw new IOException("Export stopped");
    }
}
