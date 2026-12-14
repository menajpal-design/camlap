package com.camlab.studio;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.OutputStream;

/** Same-directory staged write. The live file is never truncated or removed before the rename. */
final class DocumentIndexCommit {
    interface Content { void write(OutputStream output) throws IOException; }
    interface Replace { boolean publish(File staged, File target); }

    private DocumentIndexCommit() {}

    static void write(File target, Content content) throws IOException {
        write(target, content, File::renameTo);
    }

    static void write(File target, Content content, Replace replace) throws IOException {
        File parent = target.getParentFile();
        if (parent == null || !parent.isDirectory()) throw new IOException("Missing index directory");
        File stage = File.createTempFile(".camlab-index-", ".partial", parent);
        try {
            try (FileOutputStream output = new FileOutputStream(stage)) {
                content.write(output);
                output.getFD().sync();
            }
            if (!replace.publish(stage, target)) throw new IOException("Could not replace library index");
        } finally {
            if (stage.exists()) stage.delete();
        }
    }
}
