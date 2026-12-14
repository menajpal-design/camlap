package com.camlab.studio;

import java.awt.Color;
import java.awt.Graphics2D;
import java.awt.image.BufferedImage;
import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.util.Arrays;
import java.util.concurrent.atomic.AtomicBoolean;
import javax.imageio.ImageIO;

public final class HdWhitePaperPolicyTest {
    private static void check(boolean yes, String label) {
        if (!yes) throw new AssertionError(label);
    }

    private static void gate(HdWhitePaperPolicy.Availability expected, boolean source, boolean book,
                             boolean crop, boolean edited, String mime, int w, int h) {
        check(expected == HdWhitePaperPolicy.availability(source, book, crop, edited, mime, w, h),
                "Incorrect eligibility: " + expected);
    }

    private static byte[] jpeg(BufferedImage image) throws IOException {
        ByteArrayOutputStream out = new ByteArrayOutputStream();
        check(ImageIO.write(image, "jpeg", out), "JPEG encoder unavailable");
        return out.toByteArray();
    }

    private static int[] transform(int exif, int[] pixels, int w, int h) {
        int[] m = HdWhitePaperPolicy.orientationMatrix(exif);
        int offsetX = -Math.min(0, m[0] * (w - 1)) - Math.min(0, m[1] * (h - 1));
        int offsetY = -Math.min(0, m[2] * (w - 1)) - Math.min(0, m[3] * (h - 1));
        int width = HdWhitePaperPolicy.outputWidth(w, h, exif);
        int[] output = new int[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) {
            int xx = m[0] * x + m[1] * y + offsetX, yy = m[2] * x + m[3] * y + offsetY;
            output[yy * width + xx] = pixels[y * w + x];
        }
        return output;
    }

    private static int luma(int pixel) {
        return (((pixel >>> 16) & 255) * 77 + ((pixel >>> 8) & 255) * 150 + (pixel & 255) * 29 + 128) >> 8;
    }

    public static void main(String[] args) throws Exception {
        final String jpeg = "image/jpeg";
        gate(HdWhitePaperPolicy.Availability.READY, true, false, false, false, jpeg, 4000, 3000);
        gate(HdWhitePaperPolicy.Availability.SOURCE_MISSING, false, false, false, false, jpeg, 4000, 3000);
        gate(HdWhitePaperPolicy.Availability.BOOK, true, true, false, false, jpeg, 4000, 3000);
        gate(HdWhitePaperPolicy.Availability.AUTO_CROPPED, true, false, true, false, jpeg, 4000, 3000);
        gate(HdWhitePaperPolicy.Availability.EDITED, true, false, false, true, jpeg, 4000, 3000);
        gate(HdWhitePaperPolicy.Availability.JPEG_ONLY, true, false, false, false, "image/png", 4000, 3000);
        gate(HdWhitePaperPolicy.Availability.DIMENSIONS, true, false, false, false, jpeg, 6000, 1000);
        gate(HdWhitePaperPolicy.Availability.DIMENSIONS, true, false, false, false, jpeg, 4000, 4000);
        gate(HdWhitePaperPolicy.Availability.DIMENSIONS, true, false, false, false, jpeg, 0, 4000);
        long one = HdWhitePaperPolicy.workingBytes(4000, 3000, 1);
        long rotate = HdWhitePaperPolicy.workingBytes(4000, 3000, 6);
        check(rotate - one == 48_000_000L, "Rotation must account for a second full bitmap");
        check(HdWhitePaperPolicy.workingBytes(Integer.MAX_VALUE, Integer.MAX_VALUE, 6) == Long.MAX_VALUE,
                "Oversize dimensions must not overflow preflight");
        check(ScanImageGeometry.sampleSize(640, 480, 1600) == 1, "Small camera frame must not downsample");
        check(ScanImageGeometry.sampleSize(4032, 3024, 1600) == 2, "Typical JPEG decode bound");
        check(ScanImageGeometry.sampleSize(6400, 6400, 4000) == 2, "Decoded pixel budget");
        check(ScanImageGeometry.sampleSize(Integer.MAX_VALUE, Integer.MAX_VALUE, 1600) > 1,
                "Oversize dimension arithmetic overflow");
        check(Arrays.equals(ScanImageGeometry.resized(4032, 3024, 1600), new int[]{1600, 1200})
                && Arrays.equals(ScanImageGeometry.resized(3024, 4032, 1600), new int[]{1200, 1600}),
                "Preview limit must be independent of stored orientation");
        check(ScanImageGeometry.normalize(0) == 1 && ScanImageGeometry.normalize(9) == 1,
                "Invalid EXIF fallback");
        int[] symbols = {1, 2, 3, 4, 5, 6};
        int[][] expected = {
            {1, 2, 3, 4, 5, 6}, {3, 2, 1, 6, 5, 4}, {6, 5, 4, 3, 2, 1}, {4, 5, 6, 1, 2, 3},
            {1, 4, 2, 5, 3, 6}, {4, 1, 5, 2, 6, 3}, {6, 3, 5, 2, 4, 1}, {3, 6, 2, 5, 1, 4}
        };
        for (int i = 1; i <= 8; i++) {
            check(Arrays.equals(transform(i, symbols, 3, 2), expected[i - 1]), "EXIF orientation " + i);
        }

        int w = 2400, h = 1800;
        BufferedImage image = new BufferedImage(w, h, BufferedImage.TYPE_INT_RGB);
        Graphics2D g = image.createGraphics();
        g.setColor(new Color(215, 215, 215));
        g.fillRect(0, 0, w, h);
        g.setColor(new Color(132, 132, 132));
        g.fillRect(0, 0, w / 2, h);
        g.setColor(new Color(32, 32, 32));
        g.fillRect(225, 300, 720, 20);
        g.setColor(new Color(174, 36, 48));
        g.fillRect(1500, 600, 280, 125);
        g.dispose();
        byte[] source = jpeg(image);
        byte[] untouched = java.security.MessageDigest.getInstance("SHA-256").digest(source);
        BufferedImage full = ImageIO.read(new ByteArrayInputStream(source));
        BufferedImage sample = new BufferedImage(680, 510, BufferedImage.TYPE_INT_RGB);
        Graphics2D scale = sample.createGraphics();
        scale.drawImage(full, 0, 0, 680, 510, null);
        scale.dispose();
        int[] samples = sample.getRGB(0, 0, 680, 510, null, 0, 680);
        int beforeShadow = luma(full.getRGB(200, 1000));
        HdWhitePaperPolicy.Pixels access = new HdWhitePaperPolicy.Pixels() {
            @Override public void readRow(int y, int[] row) {
                check(row.length == w, "Processing needs a single scan line");
                full.getRGB(0, y, w, 1, row, 0, w);
            }
            @Override public void writeRow(int y, int[] row) { full.setRGB(0, y, w, 1, row, 0, w); }
        };
        HdWhitePaperPolicy.whitenRows(w, h, samples, 680, 510, access, () -> true);
        byte[] edited = jpeg(full);
        BufferedImage output = ImageIO.read(new ByteArrayInputStream(edited));
        check(output.getWidth() == w && output.getHeight() == h, "Output resolution changed");
        check(Arrays.equals(java.security.MessageDigest.getInstance("SHA-256").digest(source), untouched) && !Arrays.equals(edited, source), "Input mutated or filter absent");
        check(luma(output.getRGB(200, 1000)) > beforeShadow + 55, "Real paper shadow was not lifted");
        check(luma(output.getRGB(350, 310)) < 80, "Ink washed out");
        int stamp = output.getRGB(1550, 650);
        check(((stamp >>> 16) & 255) - ((stamp >>> 8) & 255) > 75, "Stamp lost color");

        AtomicBoolean active = new AtomicBoolean(true);
        int[] written = {0};
        try {
            HdWhitePaperPolicy.whitenRows(w, h, samples, 680, 510, new HdWhitePaperPolicy.Pixels() {
                @Override public void readRow(int y, int[] row) { access.readRow(y, row); }
                @Override public void writeRow(int y, int[] row) {
                    written[0]++;
                    active.set(false);
                }
            }, active::get);
            throw new AssertionError("Cancelled export kept processing rows");
        } catch (IOException expectedStop) {
            check(written[0] <= 32, "Cancellation should be observed at the next row block");
        }
        System.out.println("HD White paper policy: 2400×1800 edited JPEG, source bytes unchanged, real whitening, ink/stamps, eight EXIF transforms, limits and cancel passed.");
    }
}
