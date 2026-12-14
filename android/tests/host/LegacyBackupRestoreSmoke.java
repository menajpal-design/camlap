package com.camlab.studio;

import java.io.ByteArrayInputStream;
import java.io.File;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.Arrays;
import java.util.List;

public final class LegacyBackupRestoreSmoke {
    interface Attempt { void run() throws IOException; }
    static void mustRefuse(Attempt attempt) throws IOException {
        try { attempt.run(); throw new AssertionError("Invalid backup was accepted"); }
        catch (IOException expected) { }
    }
    static String parseBoundary(String json) throws IOException {
        return LegacyBackupRestore.readArchive(new ByteArrayInputStream(json.getBytes(StandardCharsets.UTF_8)));
    }

    public static void main(String[] args) throws Exception {
        Path app = Path.of(args[0]).toRealPath();
        Path docs = Files.createDirectory(app.resolve("docs"));
        Path original = Files.createDirectory(docs.resolve("doc_existing"));
        Path page = Files.write(original.resolve("p_0.jpg"), new byte[]{20, 44});
        String archive = " { \"title\": \"নথি [\\\"নকল\\\"] / কপি\" } ";
        if (!parseBoundary(archive).equals(archive)) throw new AssertionError("Archive text changed");
        mustRefuse(() -> parseBoundary("{}{}"));
        mustRefuse(() -> parseBoundary("{ \"docs\": [}"));
        mustRefuse(() -> parseBoundary("{ /* comment */ }"));
        mustRefuse(() -> parseBoundary("{ \"docs\":" + "[".repeat(12) + "]".repeat(12) + "}"));
        mustRefuse(() -> LegacyBackupRestore.readArchive(new ByteArrayInputStream(new byte[]{123, -63, 125})));
        byte[] oversized = new byte[LegacyBackupRestore.MAX_ARCHIVE + 1];
        mustRefuse(() -> LegacyBackupRestore.readArchive(new ByteArrayInputStream(oversized)));

        try (LegacyBackupRestore restore = new LegacyBackupRestore(app.toFile(), docs.toFile())) {
            if (!restore.targetExists("doc_existing")) throw new AssertionError("No collision detected");
            restore.stageDocument("doc_new");
            restore.stagePage("doc_new", "p_0.jpg", new byte[]{3, 4, 5});
            mustRefuse(() -> restore.commit(List.of("doc_new"), () -> false));
        }
        if (docs.resolve("doc_new").toFile().exists()) throw new AssertionError("Partial destination after index refusal");

        try (LegacyBackupRestore restore = new LegacyBackupRestore(app.toFile(), docs.toFile())) {
            restore.stageDocument("doc_new");
            restore.stagePage("doc_new", "p_0.jpg", new byte[]{3, 4, 5});
            restore.stageDocument("doc_existing");
            restore.stagePage("doc_existing", "p_0.jpg", new byte[]{9});
            mustRefuse(() -> restore.commit(List.of("doc_new", "doc_existing"), () -> {
                throw new AssertionError("Index should not be called when a folder collides");
            }));
        }
        if (docs.resolve("doc_new").toFile().exists() || !Arrays.equals(Files.readAllBytes(page), new byte[]{20, 44})) {
            throw new AssertionError("Collision changed a document or left a partial copy");
        }

        try (LegacyBackupRestore restore = new LegacyBackupRestore(app.toFile(), docs.toFile())) {
            restore.stageDocument("doc_new");
            restore.stagePage("doc_new", "p_0.jpg", new byte[]{3, 4, 5});
            restore.stagePage("doc_new", "p_1.jpg", new byte[]{1, 6});
            mustRefuse(() -> restore.stagePage("doc_new", "p_1.jpg", new byte[]{8}));
            restore.commit(List.of("doc_new"), () -> true);
        }
        if (!Arrays.equals(Files.readAllBytes(docs.resolve("doc_new/p_0.jpg")), new byte[]{3, 4, 5})
                || !Arrays.equals(Files.readAllBytes(docs.resolve("doc_new/p_1.jpg")), new byte[]{1, 6})
                || !Arrays.equals(Files.readAllBytes(page), new byte[]{20, 44})) {
            throw new AssertionError("Successful install changed page bytes");
        }
        File[] stages = app.toFile().listFiles((ignored, name) -> name.startsWith(".camlab-restore-"));
        if (stages == null || stages.length != 0) throw new AssertionError("Staging files remain");
        System.out.println("Bounded legacy restore: exact bytes, collision protection, rollback and malformed input refusal");
    }
}
