package com.camlab.studio;

import java.io.File;
import java.io.FilterOutputStream;
import java.io.IOException;
import java.io.OutputStream;
import java.nio.file.Files;
import java.nio.file.Path;
import java.security.MessageDigest;
import java.util.Base64;
import java.util.List;

public final class LegacyBackupWriterSmoke {
    public static void main(String[] args) throws Exception {
        Path root = Path.of(args[0]);
        Path source = Files.createDirectory(root.resolve("inputs"));
        File output = Files.createDirectory(root.resolve("exports")).toFile();
        byte[] page = new byte[2 * 1024 * 1024 + 13];
        for (int i = 0; i < page.length; i++) page[i] = (byte)((i * 23L + i / 3) & 255);
        File first = Files.write(source.resolve("first.jpg"), page).toFile();
        File second = Files.write(source.resolve("second.jpg"), new byte[]{9, 15, 24, 99}).toFile();
        String meta = "{\"id\":\"doc_1\",\"title\":\"বাংলা ‘কপি’\",\"locked\":true,"
                + "\"trashed\":true,\"folder\":\"কাগজ\",\"pages\":[\"first.jpg\",\"second.jpg\"]}";
        var entry = new LegacyBackupWriter.Entry(meta, List.of(first, second));
        LegacyBackupWriter.Encoder encoder = out -> Base64.getEncoder().wrap(new FilterOutputStream(out) {
            @Override public void close() throws IOException { flush(); }
            @Override public void write(byte[] b, int off, int len) throws IOException { out.write(b, off, len); }
        });
        File archive = LegacyBackupWriter.write(output, 123, "[\"কাগজ\"]", List.of(entry), encoder);
        File archive2 = LegacyBackupWriter.write(output, 123, "[]", List.of(), encoder);
        if (archive.equals(archive2)) throw new AssertionError("Same-time writes collided");
        byte[] hash = MessageDigest.getInstance("SHA-256").digest(Files.readAllBytes(archive.toPath()));
        try {
            LegacyBackupWriter.write(output, 456, "[]",
                    List.of(entry, new LegacyBackupWriter.Entry(meta, List.of(source.resolve("missing.jpg").toFile()))),
                    encoder);
            throw new AssertionError("Missing page was accepted");
        } catch (IOException expected) {
            if (output.list().length != 2) throw new AssertionError("Partial archive was published or retained");
        }
        if (!MessageDigest.isEqual(hash, MessageDigest.getInstance("SHA-256").digest(Files.readAllBytes(archive.toPath())))) {
            throw new AssertionError("Existing valid backup changed on error");
        }
        System.out.println(archive.toPath());
    }
}
