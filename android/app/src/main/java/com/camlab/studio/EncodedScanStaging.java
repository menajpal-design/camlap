package com.camlab.studio;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.util.HashSet;
import java.util.Set;
import java.util.UUID;
import java.util.function.BooleanSupplier;

/** Byte-for-byte, app-private staging. It never decodes or modifies an imported image. */
final class EncodedScanStaging {
    static final long MAX_SOURCE_BYTES = 32L * 1024L * 1024L;
    static final long MAX_SESSION_BYTES = 192L * 1024L * 1024L;
    private static final int COPY_BUFFER_BYTES = 64 * 1024;
    private static final long STALE_AFTER_MS = 2L * 24L * 60L * 60L * 1_000L;
    private static final Set<File> ACTIVE_SESSIONS = new HashSet<>();

    private EncodedScanStaging() {}

    static synchronized File openSession(File cacheDir) throws IOException {
        File root = new File(cacheDir, "encoded_scan_staging");
        if (!root.isDirectory() && !root.mkdirs()) throw new IOException("Cannot create scan staging");
        File[] folders = root.listFiles();
        if (folders != null) {
            long cutoff = System.currentTimeMillis() - STALE_AFTER_MS;
            for (File folder : folders) {
                if (folder.isDirectory() && folder.getName().startsWith("scan-session-")
                        && !ACTIVE_SESSIONS.contains(folder) && folder.lastModified() < cutoff) closeSession(folder);
            }
        }
        File folder = new File(root, "scan-session-" + UUID.randomUUID());
        if (!folder.mkdir()) throw new IOException("Cannot create import session");
        ACTIVE_SESSIONS.add(folder);
        return folder;
    }

    static synchronized void closeSession(File folder) {
        if (folder == null) return;
        File[] files = folder.listFiles();
        if (files != null) for (File file : files) if (file.isFile()) file.delete();
        folder.delete();
        ACTIVE_SESSIONS.remove(folder);
    }

    /**
     * The editor runs one stage at a time for this folder. Failure never publishes a
     * partial file. Limits count actual streamed bytes, not untrusted provider metadata.
     */
    static File stage(File folder, InputStream source, long sourceLimit, long sessionLimit,
                      BooleanSupplier current) throws IOException {
        if (source == null || sourceLimit <= 0 || sessionLimit <= 0) throw new IOException("No image source");
        if (!current.getAsBoolean()) throw new IOException("Import ended");
        long existing = 0L;
        File[] files = folder.listFiles();
        if (files == null) throw new IOException("Import folder unavailable");
        for (File file : files) {
            if (file.isFile()) {
                long length = file.length();
                if (length >= sessionLimit - existing) throw new IOException("Original image storage limit exceeded");
                existing += length;
            }
        }
        long limit = Math.min(sourceLimit, sessionLimit - existing);
        File partial = File.createTempFile("source-", ".part", folder);
        File complete = new File(folder, partial.getName().replace(".part", ".encoded"));
        boolean published = false;
        try {
            long bytes = 0;
            byte[] buffer = new byte[COPY_BUFFER_BYTES];
            try (FileOutputStream out = new FileOutputStream(partial)) {
                int count;
                while ((count = source.read(buffer)) != -1) {
                    if (!current.getAsBoolean()) throw new IOException("Import ended");
                    if (count <= 0 || count > limit - bytes) throw new IOException("Original image storage limit exceeded");
                    out.write(buffer, 0, count);
                    bytes += count;
                }
                if (bytes == 0 || !current.getAsBoolean()) throw new IOException("Empty or cancelled image");
            }
            if (!current.getAsBoolean() || !partial.renameTo(complete))
                throw new IOException("Original image could not be staged");
            published = true;
            return complete;
        } finally {
            if (!published) partial.delete();
        }
    }

    /** Copy exact bytes to the user's explicitly chosen destination without re-encoding. */
    static void copyExact(InputStream source, OutputStream destination, long expected) throws IOException {
        if (expected <= 0 || expected > MAX_SOURCE_BYTES) throw new IOException("Invalid encoded byte count");
        long bytes = 0;
        byte[] buffer = new byte[COPY_BUFFER_BYTES];
        int count;
        while ((count = source.read(buffer)) != -1) {
            if (count <= 0 || count > expected - bytes) throw new IOException("Original byte count changed");
            destination.write(buffer, 0, count);
            bytes += count;
        }
        if (bytes != expected) throw new IOException("Original byte count changed");
        destination.flush();
    }

    /** Choose a truthful extension from Android's probe, never from a provider's filename. */
    static String extension(String mime) {
        if ("image/jpeg".equals(mime)) return ".jpg";
        if ("image/png".equals(mime)) return ".png";
        if ("image/webp".equals(mime)) return ".webp";
        if ("image/gif".equals(mime)) return ".gif";
        if ("image/heic".equals(mime)) return ".heic";
        if ("image/heif".equals(mime)) return ".heif";
        if ("image/avif".equals(mime)) return ".avif";
        if ("image/bmp".equals(mime) || "image/x-ms-bmp".equals(mime)) return ".bmp";
        return ".bin";
    }
}
