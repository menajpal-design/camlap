package com.camlab.studio;

import java.util.Arrays;

/** Local illumination correction for photographed paper. Pure Java for host regression tests. */
final class DocumentWhitening {
    private static final int GRID_LONG_EDGE = 34;
    private final int cols, rows;
    private final int[] paper;

    private DocumentWhitening(int cols, int rows, int[] paper) {
        this.cols = cols;
        this.rows = rows;
        this.paper = paper;
    }

    static DocumentWhitening estimate(int[] pixels, int w, int h) {
        if (w <= 0 || h <= 0 || (long) w * h != pixels.length) {
            throw new IllegalArgumentException("Invalid whitening sample");
        }
        double tile = Math.max(8.0, Math.max(w, h) / (double) GRID_LONG_EDGE);
        int cols = Math.max(1, (int) Math.round(w / tile));
        int rows = Math.max(1, (int) Math.round(h / tile));
        int[] estimates = new int[rows * cols], histogram = new int[256], global = new int[256];
        for (int gy = 0; gy < rows; gy++) {
            for (int gx = 0; gx < cols; gx++) {
                Arrays.fill(histogram, 0);
                int x0 = gx * w / cols, x1 = (gx + 1) * w / cols;
                int y0 = gy * h / rows, y1 = (gy + 1) * h / rows;
                for (int y = y0; y < y1; y++) {
                    for (int x = x0; x < x1; x++) {
                        int brightness = luma(pixels[y * w + x]);
                        histogram[brightness]++;
                        global[brightness]++;
                    }
                }
                // Dark printed strokes generally occupy less than half a tile.
                estimates[gy * cols + gx] = percentile(histogram, (x1 - x0) * (y1 - y0), 82);
            }
        }
        final int pageLevel = percentile(global, pixels.length, 82);
        final int floor = Math.max(70, pageLevel * 41 / 100);
        int[] smoothed = new int[estimates.length];
        for (int gy = 0; gy < rows; gy++) {
            for (int gx = 0; gx < cols; gx++) {
                int center = estimates[gy * cols + gx];
                if (center < floor) {
                    // Do not mistake a filled dark illustration for very dark paper.
                    smoothed[gy * cols + gx] = Math.max(floor, Math.min(pageLevel, center + 70));
                    continue;
                }
                int total = center * 4, weight = 4;
                int tolerance = Math.max(13, center / 11);
                for (int dy = -1; dy <= 1; dy++) {
                    for (int dx = -1; dx <= 1; dx++) {
                        int x = gx + dx, y = gy + dy;
                        if ((dx == 0 && dy == 0) || x < 0 || x >= cols || y < 0 || y >= rows) continue;
                        int neighbor = estimates[y * cols + x];
                        if (Math.abs(neighbor - center) <= tolerance) { total += neighbor; weight++; }
                    }
                }
                smoothed[gy * cols + gx] = total / weight;
            }
        }
        return new DocumentWhitening(cols, rows, smoothed);
    }

    /** Transform one full resolution row; no full size working image is allocated. */
    void applyRow(int[] argb, int row, int height, boolean soft) {
        double v = Math.max(0, Math.min(rows - 1, ((row + 0.5) * rows / height) - 0.5));
        final int iy = (int) v, otherY = Math.min(rows - 1, iy + 1);
        final int wy = (int) ((v - iy) * 256);
        for (int x = 0; x < argb.length; x++) {
            double u = Math.max(0, Math.min(cols - 1, ((x + 0.5) * cols / argb.length) - 0.5));
            int ix = (int) u, otherX = Math.min(cols - 1, ix + 1);
            int wx = (int) ((u - ix) * 256);
            int p00 = paper[iy * cols + ix], p01 = paper[iy * cols + otherX];
            int p10 = paper[otherY * cols + ix], p11 = paper[otherY * cols + otherX];
            int a = mix(p00, p01, wx), b = mix(p10, p11, wx);
            int estimated = mix(a, b, wy);

            int pixel = argb[x];
            int red = (pixel >>> 16) & 255, green = (pixel >>> 8) & 255, blue = pixel & 255;
            int original = luma(pixel);
            int max = Math.max(red, Math.max(green, blue)), min = Math.min(red, Math.min(green, blue));
            int saturation = max - min;
            // At a hard shadow boundary the percentile of a mixed tile follows
            // the lit paper. A neutral pixel can instead match nearby shaded
            // paper; constrain the match to a narrow intensity band and radius.
            if (estimated - original >= 35 && saturation < 25 && original >= 70) {
                int best = 9, match = estimated;
                for (int gy = Math.max(0, iy - 1); gy <= Math.min(rows - 1, otherY + 1); gy++) {
                    for (int gx = Math.max(0, ix - 1); gx <= Math.min(cols - 1, otherX + 1); gx++) {
                        int candidate = paper[gy * cols + gx];
                        int difference = Math.abs(original - candidate);
                        if (difference < best && estimated - candidate >= 28) {
                            best = difference;
                            match = candidate;
                        }
                    }
                }
                estimated = match;
            }
            // Give bright paper a margin for JPEG/texture noise, not a global threshold.
            int whitePoint = Math.max(65, estimated - Math.max(6, estimated / (soft ? 34 : 19)));
            int tone = Math.min(255, (original * 255 + whitePoint / 2) / whitePoint);
            if (!soft) tone -= tone * (255 - tone) / 890; // preserve contrast in faint strokes
            // Neutral paper is de-tinted. Colored ink and stamps keep their channel differences.
            int chroma = saturation - (18 + original / 14);
            int keep = Math.max(0, Math.min(256, chroma * 12));
            // Cap the lift on saturated marks so clipping cannot wash out their color.
            int colorTone = original + (tone - original) * (max > 219 ? 23 : 43) / 100;
            int lift = colorTone - original;
            int rr = mix(tone, clamp(red + lift), keep);
            int gg = mix(tone, clamp(green + lift), keep);
            int bb = mix(tone, clamp(blue + lift), keep);
            argb[x] = (pixel & 0xff000000) | (rr << 16) | (gg << 8) | bb;
        }
    }

    private static int percentile(int[] histogram, int count, int percent) {
        int target = (count * percent + 99) / 100;
        for (int i = 0; i < histogram.length; i++) {
            target -= histogram[i];
            if (target <= 0) return i;
        }
        return 255;
    }

    private static int mix(int low, int high, int weight) { return (low * (256 - weight) + high * weight + 128) >> 8; }

    private static int clamp(int value) { return Math.max(0, Math.min(255, value)); }

    private static int luma(int pixel) {
        return (((pixel >>> 16) & 255) * 77 + ((pixel >>> 8) & 255) * 150 + (pixel & 255) * 29 + 128) >> 8;
    }
}
