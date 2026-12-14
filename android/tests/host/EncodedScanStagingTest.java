package com.camlab.studio;

import java.awt.Color;
import java.awt.image.BufferedImage;
import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.IOException;
import java.io.InputStream;
import java.nio.file.Files;
import java.util.Arrays;
import java.util.Random;
import java.util.concurrent.atomic.AtomicBoolean;
import javax.imageio.ImageIO;

public final class EncodedScanStagingTest {
    interface IOAction { void run() throws IOException; }

    private static void check(boolean pass, String message) {
        if (!pass) throw new AssertionError(message);
    }

    private static void mustFail(IOAction action, String label) {
        try {
            action.run();
            throw new AssertionError("Accepted " + label);
        } catch (IOException expected) { /* Correct bounded failure. */ }
    }

    private static int count(File folder) {
        File[] files = folder.listFiles();
        return files == null ? 0 : files.length;
    }

    private static byte[] syntheticImage() throws IOException {
        BufferedImage image = new BufferedImage(1605, 903, BufferedImage.TYPE_INT_RGB);
        Random random = new Random(88L);
        for (int y = 0; y < image.getHeight(); y++) {
            for (int x = 0; x < image.getWidth(); x++) {
                image.setRGB(x, y, new Color(random.nextInt(0x1000000)).getRGB());
            }
        }
        ByteArrayOutputStream out = new ByteArrayOutputStream();
        check(ImageIO.write(image, "png", out), "Unable to build image fixture");
        return out.toByteArray();
    }

    public static void main(String[] args) throws Exception {
        File cache = Files.createTempDirectory("camlab-original-host").toFile();
        File session = EncodedScanStaging.openSession(cache);
        try {
            byte[] original = syntheticImage();
            InputStream boundedReads = new ByteArrayInputStream(original) {
                @Override public int read(byte[] data, int off, int size) {
                    check(size <= 65536, "Oversized read buffer");
                    return super.read(data, off, size);
                }
            };
            File staged = EncodedScanStaging.stage(session, boundedReads, original.length,
                    original.length + 10L, () -> true);
            check(staged.length() == original.length, "Encoded byte count changed");
            check(Arrays.equals(Files.readAllBytes(staged.toPath()), original), "Stage changed image bytes");
            BufferedImage decoded = ImageIO.read(staged);
            check(decoded.getWidth() == 1605 && decoded.getHeight() == 903, "Stage downscaled image");
            ByteArrayOutputStream exported = new ByteArrayOutputStream();
            try (InputStream in = Files.newInputStream(staged.toPath())) {
                EncodedScanStaging.copyExact(in, exported, staged.length());
            }
            check(Arrays.equals(original, exported.toByteArray()), "Export changed image bytes");
            check(count(session) == 1, "Unexpected stage files");

            mustFail(() -> EncodedScanStaging.stage(session, new ByteArrayInputStream(new byte[12]),
                    8, original.length + 100L, () -> true), "source byte overflow");
            mustFail(() -> EncodedScanStaging.stage(session, new ByteArrayInputStream(new byte[12]),
                    20, original.length + 10L, () -> true), "session quota overflow");
            mustFail(() -> EncodedScanStaging.stage(session, new ByteArrayInputStream(new byte[0]),
                    20, original.length + 10L, () -> true), "empty source");
            AtomicBoolean alive = new AtomicBoolean(true);
            InputStream cancelled = new ByteArrayInputStream(new byte[12]) {
                @Override public int read(byte[] data, int off, int size) {
                    alive.set(false);
                    return super.read(data, off, size);
                }
            };
            mustFail(() -> EncodedScanStaging.stage(session, cancelled,
                    20, original.length + 20L, alive::get), "cancelled source");
            mustFail(() -> EncodedScanStaging.copyExact(new ByteArrayInputStream(new byte[3]),
                    new ByteArrayOutputStream(), 4), "truncated original");
            mustFail(() -> EncodedScanStaging.copyExact(new ByteArrayInputStream(new byte[5]),
                    new ByteArrayOutputStream(), 4), "changed original byte count");
            check(count(session) == 1, "Cancelled or failed stage left a partial file");
            check(".png".equals(EncodedScanStaging.extension("image/png"))
                    && ".bin".equals(EncodedScanStaging.extension("unknown")), "Untruthful export extension");
        } finally {
            EncodedScanStaging.closeSession(session);
            check(!session.exists(), "Closing session did not remove sensitive staged inputs");
            new File(cache, "encoded_scan_staging").delete();
            cache.delete();
        }
        System.out.println("EncodedScanStaging: 64 KiB bounded reads, image byte/dimension identity, caps and cleanup passed.");
    }
}
