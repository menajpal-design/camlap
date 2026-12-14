package com.camlab.studio;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.nio.ByteBuffer;
import java.nio.charset.CodingErrorAction;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.List;
import java.util.UUID;

/** Private staging for bounded Cam Lab v1 library copies. Existing library files are never replaced. */
final class LegacyBackupRestore implements AutoCloseable {
    static final int MAX_ARCHIVE = 12 * 1024 * 1024;
    static final int MAX_PAGE = 8 * 1024 * 1024;
    static final int MAX_DOCUMENTS = 500;
    static final int MAX_PAGES = 2000;
    private final File stage;
    private final File targetRoot;
    private final List<File> moved = new ArrayList<>();
    private boolean committed;

    interface IndexPublish { boolean publish(); }

    LegacyBackupRestore(File appDirectory, File documents) throws IOException {
        File app = appDirectory.getCanonicalFile();
        targetRoot = documents.getCanonicalFile();
        if (!app.equals(targetRoot.getParentFile()) || !documents.getName().equals(targetRoot.getName())) {
            throw new IOException("লাইব্রেরি ফোল্ডার যাচাই করা যায়নি।");
        }
        stage = new File(app, ".camlab-restore-" + UUID.randomUUID());
        if (!stage.mkdir()) throw new IOException("রিস্টোরের জন্য অস্থায়ী ফোল্ডার তৈরি হয়নি।");
    }

    static boolean safeId(String id) {
        return id != null && id.matches("[A-Za-z0-9][A-Za-z0-9_-]{0,127}");
    }

    static String readArchive(InputStream source) throws IOException {
        if (source == null) throw new IOException("ব্যাকআপ ফাইল খোলা যায়নি।");
        ByteArrayOutputStream bytes = new ByteArrayOutputStream();
        byte[] buffer = new byte[32768];
        int count;
        while ((count = source.read(buffer)) != -1) {
            if (count == 0) throw new IOException("ব্যাকআপ ফাইল পুরোপুরি পড়া যায়নি।");
            if (count > MAX_ARCHIVE - bytes.size()) throw new IOException("পুরোনো ব্যাকআপের সীমা ১২ MiB।");
            bytes.write(buffer, 0, count);
        }
        String json = StandardCharsets.UTF_8.newDecoder().onMalformedInput(CodingErrorAction.REPORT)
                .onUnmappableCharacter(CodingErrorAction.REPORT).decode(ByteBuffer.wrap(bytes.toByteArray())).toString();
        char[] stack = new char[12];
        int depth = 0;
        boolean entered = false, quoted = false, escaped = false;
        for (int i = 0; i < json.length(); i++) {
            char ch = json.charAt(i);
            if (quoted) {
                if (escaped) escaped = false;
                else if (ch == '\\') escaped = true;
                else if (ch == '"') quoted = false;
            } else if (depth == 0) {
                if (ch == ' ' || ch == '\t' || ch == '\r' || ch == '\n') continue;
                if (entered || ch != '{') throw new IOException("ব্যাকআপের JSON গঠন সমর্থিত নয়।");
                entered = true;
                stack[depth++] = ch;
            } else {
                if (ch == '"') quoted = true;
                else if (ch == '[' || ch == '{') {
                    if (depth == stack.length) throw new IOException("ব্যাকআপের গঠন সমর্থিত নয়।");
                    stack[depth++] = ch;
                } else if (ch == ']' || ch == '}') {
                    char open = stack[--depth];
                    if ((open == '[' && ch != ']') || (open == '{' && ch != '}')) {
                        throw new IOException("ব্যাকআপের গঠন অসম্পূর্ণ।");
                    }
                } else if (ch == '\'' || ch == '/' || ch == '#' || ch == ';' || ch == '=' || ch == '\\') {
                    throw new IOException("ব্যাকআপের JSON গঠন সমর্থিত নয়।");
                }
            }
        }
        if (!entered || quoted || depth != 0) throw new IOException("ব্যাকআপের গঠন অসম্পূর্ণ।");
        return json;
    }

    boolean targetExists(String id) throws IOException {
        return child(targetRoot, id).exists();
    }

    void stageDocument(String id) throws IOException {
        if (!child(stage, id).mkdir()) throw new IOException("একটি ডকুমেন্ট স্টেজ করা যায়নি।");
    }

    void stagePage(String id, String name, byte[] bytes) throws IOException {
        if (name == null || !name.matches("[A-Za-z0-9][A-Za-z0-9_-]{0,179}\\.jpg")
                || bytes == null || bytes.length == 0 || bytes.length > MAX_PAGE) {
            throw new IOException("ব্যাকআপের একটি পেজ সমর্থিত নয়।");
        }
        File folder = child(stage, id);
        File page = new File(folder, name);
        if (!folder.isDirectory() || !page.createNewFile()) {
            throw new IOException("ব্যাকআপের পেজের নাম পুনরাবৃত্ত বা ফোল্ডার অনুপস্থিত।");
        }
        try (FileOutputStream out = new FileOutputStream(page)) {
            out.write(bytes);
            out.getFD().sync();
        }
    }

    void commit(List<String> ids, IndexPublish indexPublish) throws IOException {
        if (committed || !moved.isEmpty()) throw new IOException("রিস্টোর আগে থেকেই শুরু হয়েছে।");
        if (!ids.isEmpty() && !targetRoot.isDirectory() && !targetRoot.mkdir()) {
            throw new IOException("লাইব্রেরি ফোল্ডার তৈরি হয়নি।");
        }
        for (String id : ids) {
            File source = child(stage, id);
            File target = child(targetRoot, id);
            if (!source.isDirectory() || target.exists() || !source.renameTo(target)) {
                throw new IOException("আগের ডকুমেন্ট বদলানো ছাড়াই রিস্টোর করা যায়নি।");
            }
            moved.add(target);
        }
        if (!indexPublish.publish()) throw new IOException("লাইব্রেরির আগের সূচি বদলানো হয়নি। রিস্টোর হয়নি।");
        committed = true;
    }

    private static File child(File root, String id) throws IOException {
        if (!safeId(id)) throw new IOException("ব্যাকআপের ডকুমেন্ট আইডি সমর্থিত নয়।");
        File file = new File(root, id);
        if (!file.equals(file.getCanonicalFile())) throw new IOException("ব্যাকআপ ফোল্ডার যাচাই করা যায়নি।");
        return file;
    }

    @Override public void close() {
        if (!committed) for (File folder : moved) removeStage(folder);
        removeStage(stage);
    }

    private static void removeStage(File file) {
        try {
            if (!file.equals(file.getCanonicalFile())) return;
            if (file.isDirectory()) {
                File[] contents = file.listFiles();
                if (contents == null) return;
                for (File child : contents) removeStage(child);
            }
            file.delete();
        } catch (IOException ignored) {
            // Keep unresolved paths. Never try to delete a different path on cleanup failure.
        }
    }
}
