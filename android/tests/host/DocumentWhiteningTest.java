package com.camlab.studio;

import java.awt.Color;
import java.awt.Font;
import java.awt.Graphics2D;
import java.awt.RenderingHints;
import java.awt.image.BufferedImage;
import java.io.File;
import javax.imageio.ImageIO;

final class DocumentWhiteningTest {
    private static final int W = 1100, H = 850;

    static void require(boolean passed, String message) {
        if (!passed) throw new AssertionError(message);
    }

    static int pixel(int r, int g, int b) {
        return 0xff000000 | (r << 16) | (g << 8) | b;
    }

    static int minRgb(int p) { return Math.min((p >>> 16) & 255, Math.min((p >>> 8) & 255, p & 255)); }

    static int maxRgb(int p) { return Math.max((p >>> 16) & 255, Math.max((p >>> 8) & 255, p & 255)); }

    static BufferedImage fixture(boolean hardShadow) {
        BufferedImage src = new BufferedImage(W, H, BufferedImage.TYPE_INT_ARGB);
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) {
            double u = x / (double) W, v = y / (double) H;
            int illumination = hardShadow ? (x < W * 2 / 5 ? 111 : 213) + (int) (v * 19) : 119 + (int) (103 * u + 10 * v);
            int noise = (x * 7919 + y * 479) % 9 - 4;
            int base = illumination + noise;
            src.setRGB(x, y, pixel(base + 8, base, base - 9));
        }
        Graphics2D g = src.createGraphics();
        g.setRenderingHint(RenderingHints.KEY_TEXT_ANTIALIASING, RenderingHints.VALUE_TEXT_ANTIALIAS_ON);
        g.setFont(new Font("Noto Sans Bengali", Font.BOLD, 62));
        g.setColor(new Color(33, 29, 28));
        g.drawString("বাংলা লেখা", 80, 151);
        g.setFont(new Font("SansSerif", Font.BOLD, 56));
        g.drawString("Cam Lab scanner", 80, 258);
        g.dispose();
        for (int y = 350; y < 680; y++) for (int x = 80; x < 1020; x++) {
            if (y % 83 < 3) { // Three-pixel pencil lines stay visibly darker than nearby paper.
                int original = src.getRGB(x, y);
                src.setRGB(x, y, pixel(((original >>> 16) & 255) * 80 / 100,
                    ((original >>> 8) & 255) * 80 / 100, (original & 255) * 80 / 100));
            }
        }
        for (int y = 673; y < 715; y++) for (int x = 121; x < 155; x++) src.setRGB(x,y,pixel(166,32,41));
        for (int y = 673; y < 715; y++) for (int x = 801; x < 835; x++) src.setRGB(x,y,pixel(22,72,165));
        return src;
    }

    static BufferedImage process(BufferedImage input, boolean soft) {
        int w = input.getWidth(), h = input.getHeight();
        int sw = Math.min(680, w), sh = Math.max(1, (int) Math.round(h * sw / (double) w));
        BufferedImage sample = new BufferedImage(sw, sh, BufferedImage.TYPE_INT_ARGB);
        Graphics2D sampler = sample.createGraphics();
        sampler.setRenderingHint(RenderingHints.KEY_INTERPOLATION, RenderingHints.VALUE_INTERPOLATION_BILINEAR);
        sampler.drawImage(input, 0, 0, sw, sh, null);
        sampler.dispose();
        DocumentWhitening filter = DocumentWhitening.estimate(sample.getRGB(0, 0, sw, sh, null, 0, sw), sw, sh);
        BufferedImage output = new BufferedImage(w, h, BufferedImage.TYPE_INT_ARGB);
        int[] row = new int[w];
        for (int y = 0; y < h; y++) {
            input.getRGB(0, y, w, 1, row, 0, w);
            filter.applyRow(row, y, h, soft);
            output.setRGB(0, y, w, 1, row, 0, w);
        }
        return output;
    }

    static void checkFixture(BufferedImage result) {
        for (int x : new int[]{10, 95, 220, 365, 505, 711, 985, 1090}) {
            for (int y : new int[]{25, 335, 730, 829}) {
                require(minRgb(result.getRGB(x,y)) >= 245,
                    "paper still visibly gray at " + x + "," + y + " (" + minRgb(result.getRGB(x,y)) + ")");
            }
            if (x >= 80 && x <= 1019) {
                require(maxRgb(result.getRGB(x,415)) <= 219, "faint pencil was erased at " + x);
            }
        }
        int red = result.getRGB(136, 690), blue = result.getRGB(815, 690);
        require(((red >>> 16) & 255) - ((red >>> 8) & 255) >= 85, "red stamp lost its color");
        require((blue & 255) - ((blue >>> 16) & 255) >= 85, "blue stamp lost its color");
    }

    public static void main(String[] args) throws Exception {
        BufferedImage src = fixture(false);
        BufferedImage white = process(src, false);
        checkFixture(white);
        BufferedImage hard = process(fixture(true), false);
        checkFixture(hard);
        require(minRgb(hard.getRGB(438, 335)) >= 245, "gray fringe on shaded side of the fold");
        BufferedImage blank = new BufferedImage(1, 1, BufferedImage.TYPE_INT_ARGB);
        blank.setRGB(0, 0, 0xb8999999);
        int one = process(blank, false).getRGB(0,0);
        require((one >>> 24) == 184 && minRgb(one) == 255, "one-pixel image or opacity changed unexpectedly");
        BufferedImage soft = process(src, true);
        require(minRgb(soft.getRGB(95, 25)) >= 235, "soft filter did not lift shadow");
        if (args.length == 2) {
            ImageIO.write(src, "png", new File(args[0]));
            ImageIO.write(white, "png", new File(args[1]));
        }
        System.out.println("DocumentWhitening: gradient and hard shadows lifted; pencil, stamps and alpha preserved.");
    }
}
