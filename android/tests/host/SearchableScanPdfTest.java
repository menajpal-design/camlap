package com.camlab.studio;

import java.awt.Color;
import java.awt.Graphics2D;
import java.awt.image.BufferedImage;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.util.List;
import javax.imageio.ImageIO;

public class SearchableScanPdfTest {
    public static void main(String[] args) throws Exception {
        BufferedImage image = new BufferedImage(360, 600, BufferedImage.TYPE_INT_RGB);
        Graphics2D g = image.createGraphics();
        g.setColor(Color.WHITE);
        g.fillRect(0, 0, 360, 600);
        g.setColor(Color.DARK_GRAY);
        g.fillRect(50, 50, 180, 18);
        g.fillRect(50, 95, 180, 18);
        g.dispose();
        ByteArrayOutputStream jpg = new ByteArrayOutputStream();
        if (!ImageIO.write(image, "jpeg", jpg)) throw new AssertionError("ImageIO JPEG unavailable");
        byte[] jpeg = jpg.toByteArray();
        try (SearchableScanPdf pdf = new SearchableScanPdf(new File(args[0]), 595, 842)) {
            pdf.addPage(jpeg, 360, 600, List.of(
                    new SearchableScanPdf.Line("বাংলা পরীক্ষা English invoice", .12f, .08f, .74f, .115f),
                    new SearchableScanPdf.Line("মূল্য ১,২৫০ টাকা", .12f, .15f, .74f, .185f),
                    new SearchableScanPdf.Line("INVALID BOUNDS", .8f, .9f, .1f, .1f)
            ));
            pdf.addPage(jpeg, 360, 600, List.of(
                    new SearchableScanPdf.Line("দ্বিতীয় পৃষ্ঠা — Scan 2", .12f, .08f, .74f, .115f)));
            pdf.finish();
        }
        try (SearchableScanPdf pdf = new SearchableScanPdf(new File(args[1]), 595, 842)) {
            pdf.addPage(jpeg, 360, 600, List.of());
            pdf.finish();
        }
    }
}
