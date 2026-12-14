package com.camlab.studio;

import java.io.BufferedOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.OutputStream;
import java.nio.charset.StandardCharsets;
import java.util.List;
import java.util.UUID;

/** Streams the unchanged v1 backup format; never publishes a partial archive. */
final class LegacyBackupWriter {
    interface Encoder {
        // Closing this stream must finish Base64 padding without closing the destination.
        OutputStream wrap(OutputStream destination);
    }

    static final class Entry {
        final String metadataJson;
        final List<File> pages;

        Entry(String metadataJson, List<File> pages) {
            this.metadataJson = metadataJson;
            this.pages = pages;
        }
    }

    private LegacyBackupWriter() {}

    static File write(File directory, long exportedAt, String folderArrayJson, List<Entry> entries,
                      Encoder encoder) throws IOException {
        if (!directory.isDirectory()) throw new IOException("ব্যাকআপ ফোল্ডার খোলা যায়নি।");
        File target = new File(directory, "camlab_backup_" + exportedAt + "_" + UUID.randomUUID()
                + ".camlab.json");
        File staging = File.createTempFile(".camlab-backup-", ".partial", directory);
        try {
            try (FileOutputStream file = new FileOutputStream(staging);
                 OutputStream out = new BufferedOutputStream(file)) {
                json(out, "{\"version\":1,\"app\":\"camlab\",\"exportedAt\":" + exportedAt
                        + ",\"folders\":" + folderArrayJson + ",\"docs\":[");
                byte[] buffer = new byte[64 * 1024];
                boolean first = true;
                for (Entry entry : entries) {
                    String metadata = entry.metadataJson;
                    if (!metadata.startsWith("{") || !metadata.endsWith("}") || metadata.length() < 3) {
                        throw new IOException("ডকুমেন্টের তথ্য লেখা যায়নি।");
                    }
                    if (!first) json(out, ",");
                    first = false;
                    json(out, metadata.substring(0, metadata.length() - 1) + ",\"pageDataB64\":[");
                    boolean firstPage = true;
                    for (File page : entry.pages) {
                        if (!page.isFile() || page.length() <= 0) {
                            throw new IOException("লাইব্রেরির একটি পেজ পাওয়া যায়নি। কোনো ব্যাকআপ তৈরি হয়নি।");
                        }
                        if (!firstPage) json(out, ",");
                        firstPage = false;
                        json(out, "\"");
                        long expected = page.length();
                        long copied = 0;
                        try (FileInputStream input = new FileInputStream(page);
                             OutputStream encoded = encoder.wrap(out)) {
                            int read;
                            while ((read = input.read(buffer)) != -1) {
                                encoded.write(buffer, 0, read);
                                copied += read;
                            }
                        }
                        if (copied != expected || page.length() != expected) {
                            throw new IOException("ব্যাকআপ চলাকালে একটি পেজ বদলেছে। আবার চেষ্টা করুন।");
                        }
                        json(out, "\"");
                    }
                    json(out, "]}");
                }
                json(out, "]}");
                out.flush();
                file.getFD().sync();
            }
            if (target.exists() || !staging.renameTo(target)) {
                throw new IOException("ব্যাকআপ ফাইল সেভ হয়নি।");
            }
            return target;
        } finally {
            if (staging.isFile()) staging.delete();
        }
    }

    private static void json(OutputStream out, String value) throws IOException {
        out.write(value.getBytes(StandardCharsets.UTF_8));
    }
}
