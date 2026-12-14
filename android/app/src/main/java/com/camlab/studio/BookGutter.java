package com.camlab.studio;

/** Pixel-exact straight split; no overlap, interpolation, clipping or guessed curvature. */
final class BookGutter {
    static final int MIN_PERCENT = 15, MAX_PERCENT = 85;
    static final long MAX_PIXELS = 4_000_000L;

    static final class Part {
        final int x, y, width, height;
        Part(int x, int y, int width, int height) {
            this.x = x; this.y = y; this.width = width; this.height = height;
        }
    }

    private BookGutter() {}

    static Part[] split(int width, int height, boolean vertical, int percent, boolean reverse) {
        int axis = vertical ? width : height;
        if (width < 1 || height < 1 || axis < 2 || percent < MIN_PERCENT || percent > MAX_PERCENT
                || (long) width * height > MAX_PIXELS) throw new IllegalArgumentException("Unsupported spread size or gutter");
        int at = Math.max(1, Math.min(axis - 1, (int) ((long) axis * percent / 100)));
        Part first = vertical ? new Part(0, 0, at, height) : new Part(0, 0, width, at);
        Part second = vertical ? new Part(at, 0, width - at, height) : new Part(0, at, width, height - at);
        return reverse ? new Part[]{second, first} : new Part[]{first, second};
    }
}
