package com.camlab.studio;

import java.awt.Color;
import java.awt.Font;
import java.awt.Graphics2D;
import java.awt.image.BufferedImage;

public final class BookGutterTest {
    public static void main(String[] args) {
        for (boolean vertical : new boolean[]{true, false}) {
            BookGutter.Part[] parts = BookGutter.split(401, 301, vertical, 43, false);
            BufferedImage spread = new BufferedImage(401, 301, BufferedImage.TYPE_INT_RGB);
            Graphics2D g = spread.createGraphics();
            Color[] colors = {new Color(0xFAF3E7), new Color(0xDBEAF8)};
            for (int i = 0; i < parts.length; i++) {
                BookGutter.Part p = parts[i];
                g.setColor(colors[i]);
                g.fillRect(p.x, p.y, p.width, p.height);
                g.setFont(new Font(Font.SANS_SERIF, Font.BOLD, 18));
                g.setColor(Color.BLACK);
                g.drawString("PAGE " + (i + 1), p.x + 10, p.y + 30);
                for (int line = 0; line < 6; line++)
                    g.drawLine(p.x + 10, p.y + 42 + 8 * line, p.x + p.width - 10, p.y + 42 + 8 * line);
            }
            g.dispose();
            BookGutter.Part[] reverse = BookGutter.split(401, 301, vertical, 43, true);
            check((vertical ? parts[0].width : parts[0].height) == (vertical ? 172 : 129), "Incorrect rounding");
            boolean[][] visited = new boolean[301][401];
            for (int i = 0; i < parts.length; i++) {
                BookGutter.Part p = parts[i], r = reverse[1 - i];
                check(p.x == r.x && p.y == r.y && p.width == r.width && p.height == r.height,
                        "Reading order changed coordinates");
                BufferedImage selected = spread.getSubimage(p.x, p.y, p.width, p.height);
                int ink = 0;
                for (int y = 0; y < p.height; y++) for (int x = 0; x < p.width; x++) {
                    check(!visited[p.y + y][p.x + x], "Source pixel used twice");
                    visited[p.y + y][p.x + x] = true;
                    int rgb = selected.getRGB(x, y);
                    check(rgb == Color.BLACK.getRGB() || rgb == colors[i].getRGB(), "Other page spilled across gutter");
                    if (rgb == Color.BLACK.getRGB()) ink++;
                }
                check(ink > 600, "Unexpected text/pattern loss");
            }
            for (boolean[] row : visited) for (boolean pixel : row) check(pixel, "Source pixel omitted");
        }
        for (int[] rejected : new int[][]{{1, 100, 50}, {100, 100, 9}, {3000, 3000, 50}}) {
            try {
                BookGutter.split(rejected[0], rejected[1], true, rejected[2], false);
                throw new AssertionError("Unsupported input accepted");
            } catch (IllegalArgumentException expected) { /* guarded before allocation */ }
        }
        System.out.println("Book gutter: exact patterned page separation, order, bounds and coverage passed");
    }

    private static void check(boolean condition, String message) {
        if (!condition) throw new AssertionError(message);
    }
}
