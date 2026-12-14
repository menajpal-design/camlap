package com.camlab.studio;

import java.io.File;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.util.Arrays;
import java.util.Objects;

public final class DocumentIndexCommitSmoke {
    private static byte[] bytes(String s) { return s.getBytes(StandardCharsets.UTF_8); }

    public static void main(String[] args) throws Exception {
        File directory = new File(args[0]);
        File target = new File(directory, "camlab_docs.json");
        byte[] original = bytes("{\"docs\":[{\"title\":\"মূল\"}]}");
        byte[] next = bytes("{\"docs\":[{\"title\":\"নতুন\"}]}");
        DocumentIndexCommit.write(target, out -> out.write(original));
        verify(target, original);
        try {
            DocumentIndexCommit.write(target, out -> {
                out.write(next, 0, 3);
                throw new IOException("injected output failure");
            });
            throw new AssertionError("A failed write succeeded");
        } catch (IOException expected) { verify(target, original); }
        try {
            DocumentIndexCommit.write(target, out -> out.write(next), (stage, live) -> {
                verify(live, original);
                verify(stage, next);
                if (!stage.getParentFile().equals(live.getParentFile())) {
                    throw new AssertionError("Staging is not in the target directory");
                }
                return false;
            });
            throw new AssertionError("A failed rename succeeded");
        } catch (IOException expected) { verify(target, original); }
        DocumentIndexCommit.write(target, out -> out.write(next));
        verify(target, next);
        if (Objects.requireNonNull(directory.list()).length != 1) throw new AssertionError("Orphan index staging files");
        System.out.println("Library index: byte-identical old index after write and rename failures; full new index after commit");
    }

    private static void verify(File file, byte[] expected) {
        try {
            if (!Arrays.equals(Files.readAllBytes(file.toPath()), expected)) throw new AssertionError("Index bytes changed");
        } catch (IOException e) { throw new AssertionError(e); }
    }
}
