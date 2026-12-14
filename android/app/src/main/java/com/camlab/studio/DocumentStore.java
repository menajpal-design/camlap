package com.camlab.studio;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.net.Uri;
import android.util.Base64;
import android.util.Base64OutputStream;
import android.util.JsonReader;
import android.util.JsonToken;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.IOException;
import java.io.StringReader;
import java.nio.charset.StandardCharsets;
import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Date;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import java.util.UUID;

/**
 * Local persistent document repository for camlab.
 * Stores metadata in filesDir/camlab_docs.json and page JPEGs in filesDir/docs/<docId>/.
 */
public final class DocumentStore {

    private static final String STORE_FILE = "camlab_docs.json";
    private static final String DOCS_DIR = "docs";

    public static final String[] DEFAULT_TAGS = new String[]{
            "আইডি কার্ড", "আইডি ফটো", "বই", "রসিদ", "অফিশিয়াল"
    };

    public static final class DocItem {
        public String id;
        public String title;
        public long created;
        public long updated;
        public String folder = "";
        public List<String> tags = new ArrayList<>();
        public List<String> pages = new ArrayList<>();
        public boolean trashed = false;
        public long trashedAt = 0L;
        public boolean locked = false;

        public JSONObject toJson() throws Exception {
            JSONObject obj = new JSONObject();
            obj.put("id", id);
            obj.put("title", title);
            obj.put("created", created);
            obj.put("updated", updated);
            obj.put("folder", folder == null ? "" : folder);
            obj.put("trashed", trashed);
            obj.put("trashedAt", trashedAt);
            obj.put("locked", locked);

            JSONArray tArr = new JSONArray();
            if (tags != null) {
                for (String t : tags) tArr.put(t);
            }
            obj.put("tags", tArr);

            JSONArray pArr = new JSONArray();
            if (pages != null) {
                for (String p : pages) pArr.put(p);
            }
            obj.put("pages", pArr);
            return obj;
        }

        public static DocItem fromJson(JSONObject obj) {
            DocItem item = new DocItem();
            item.id = obj.optString("id", UUID.randomUUID().toString());
            item.title = obj.optString("title", "ডকুমেন্ট");
            item.created = obj.optLong("created", System.currentTimeMillis());
            item.updated = obj.optLong("updated", item.created);
            item.folder = obj.optString("folder", "");
            item.trashed = obj.optBoolean("trashed", false);
            item.trashedAt = obj.optLong("trashedAt", 0L);
            item.locked = obj.optBoolean("locked", false);

            JSONArray tArr = obj.optJSONArray("tags");
            if (tArr != null) {
                for (int i = 0; i < tArr.length(); i++) {
                    String s = tArr.optString(i, "");
                    if (!s.isEmpty()) item.tags.add(s);
                }
            }
            JSONArray pArr = obj.optJSONArray("pages");
            if (pArr != null) {
                for (int i = 0; i < pArr.length(); i++) {
                    String s = pArr.optString(i, "");
                    if (!s.isEmpty()) item.pages.add(s);
                }
            }
            return item;
        }
    }

    public static final class StorageStats {
        public int activeDocCount;
        public int trashedDocCount;
        public int totalPages;
        public long totalBytes;
    }

    private static final Object LOCK = new Object();
    private static boolean loaded = false;
    private static boolean indexReadFailed = false;
    private static final List<DocItem> docs = new ArrayList<>();
    private static final List<String> folders = new ArrayList<>();

    private DocumentStore() {}

    public static void ensureLoaded(Context ctx) {
        synchronized (LOCK) {
            if (loaded) return;
            loadInternal(ctx);
            loaded = true;
        }
    }

    public static void reload(Context ctx) {
        synchronized (LOCK) {
            loadInternal(ctx);
            loaded = true;
        }
    }

    private static void loadInternal(Context ctx) {
        indexReadFailed = false;
        docs.clear();
        folders.clear();
        File f = new File(ctx.getFilesDir(), STORE_FILE);
        if (!f.exists()) {
            File[] stored = new File(ctx.getFilesDir(), DOCS_DIR).listFiles();
            indexReadFailed = stored != null && stored.length > 0;
            return;
        }
        try (FileInputStream fis = new FileInputStream(f)) {
            byte[] data = readAllBytes(fis);
            String jsonStr = new String(data, StandardCharsets.UTF_8);
            JSONObject root = new JSONObject(jsonStr);
            JSONArray fArr = root.optJSONArray("folders");
            if (fArr != null) {
                for (int i = 0; i < fArr.length(); i++) {
                    String name = fArr.optString(i, "").trim();
                    if (!name.isEmpty() && !folders.contains(name)) folders.add(name);
                }
            }
            JSONArray dArr = root.optJSONArray("docs");
            if (dArr == null) {
                indexReadFailed = true;
            } else {
                for (int i = 0; i < dArr.length(); i++) {
                    JSONObject o = dArr.optJSONObject(i);
                    if (o == null) indexReadFailed = true;
                    else docs.add(DocItem.fromJson(o));
                }
            }
        } catch (Exception ignored) { indexReadFailed = true; }
    }

    private static boolean saveInternal(Context ctx) {
        try {
            if (indexReadFailed) throw new IOException("Refusing to replace an unreadable library index");
            JSONObject root = new JSONObject();
            root.put("version", 1);
            root.put("app", "camlab");
            JSONArray fArr = new JSONArray();
            for (String fn : folders) fArr.put(fn);
            root.put("folders", fArr);
            JSONArray dArr = new JSONArray();
            for (DocItem item : docs) dArr.put(item.toJson());
            root.put("docs", dArr);

            File target = new File(ctx.getFilesDir(), STORE_FILE);
            byte[] encoded = root.toString(2).getBytes(StandardCharsets.UTF_8);
            DocumentIndexCommit.write(target, out -> out.write(encoded));
            return true;
        } catch (Exception error) {
            android.util.Log.w("CamLabDocumentStore", "Library index could not be saved", error);
            return false;
        }
    }

    public static File getDocDir(Context ctx, String docId) {
        File dir = new File(new File(ctx.getFilesDir(), DOCS_DIR), docId);
        if (!dir.exists()) dir.mkdirs();
        return dir;
    }

    public static File getPageFile(Context ctx, String docId, String pageFileName) {
        return new File(getDocDir(ctx, docId), pageFileName);
    }

    public static List<DocItem> getActiveDocs(Context ctx) {
        synchronized (LOCK) {
            ensureLoaded(ctx);
            List<DocItem> out = new ArrayList<>();
            for (DocItem d : docs) {
                if (!d.trashed) out.add(d);
            }
            return out;
        }
    }

    public static List<DocItem> getTrashedDocs(Context ctx) {
        synchronized (LOCK) {
            ensureLoaded(ctx);
            List<DocItem> out = new ArrayList<>();
            for (DocItem d : docs) {
                if (d.trashed) out.add(d);
            }
            return out;
        }
    }

    public static DocItem getById(Context ctx, String id) {
        if (id == null || id.isEmpty()) return null;
        synchronized (LOCK) {
            ensureLoaded(ctx);
            for (DocItem d : docs) {
                if (id.equals(d.id)) return d;
            }
            return null;
        }
    }

    public static List<String> getFolders(Context ctx) {
        synchronized (LOCK) {
            ensureLoaded(ctx);
            return new ArrayList<>(folders);
        }
    }

    public static boolean addFolder(Context ctx, String name) {
        if (name == null) return false;
        String clean = name.trim();
        if (clean.isEmpty()) return false;
        synchronized (LOCK) {
            ensureLoaded(ctx);
            if (folders.contains(clean)) return false;
            folders.add(clean);
            saveInternal(ctx);
            return true;
        }
    }

    public static void deleteFolder(Context ctx, String name) {
        if (name == null) return;
        synchronized (LOCK) {
            ensureLoaded(ctx);
            folders.remove(name);
            for (DocItem d : docs) {
                if (name.equals(d.folder)) d.folder = "";
            }
            saveInternal(ctx);
        }
    }

    public static String getDocNamePrefix(Context ctx) {
        if (ctx == null) return "camlab_";
        String pref = ctx.getSharedPreferences("camlab_prefs", Context.MODE_PRIVATE)
                .getString("doc_name_prefix", "camlab_");
        if (pref == null || pref.trim().isEmpty()) return "camlab_";
        return pref.trim();
    }

    public static void setDocNamePrefix(Context ctx, String prefix) {
        if (ctx == null) return;
        String clean = (prefix == null || prefix.trim().isEmpty()) ? "camlab_" : prefix.trim();
        ctx.getSharedPreferences("camlab_prefs", Context.MODE_PRIVATE)
                .edit().putString("doc_name_prefix", clean).apply();
    }

    public static String getMasterPin(Context ctx) {
        if (ctx == null) return "";
        String pin = ctx.getSharedPreferences("camlab_prefs", Context.MODE_PRIVATE)
                .getString("master_pin", "");
        return pin == null ? "" : pin.trim();
    }

    public static void setMasterPin(Context ctx, String pin) {
        if (ctx == null) return;
        ctx.getSharedPreferences("camlab_prefs", Context.MODE_PRIVATE)
                .edit().putString("master_pin", pin == null ? "" : pin.trim()).apply();
    }

    public static String defaultTitle() {
        SimpleDateFormat sdf = new SimpleDateFormat("dd MMM HH:mm", Locale.getDefault());
        return "camlab_" + sdf.format(new Date());
    }

    public static String defaultTitle(Context ctx) {
        SimpleDateFormat sdf = new SimpleDateFormat("dd MMM HH:mm", Locale.getDefault());
        return getDocNamePrefix(ctx) + sdf.format(new Date());
    }

    public static DocItem createDoc(Context ctx, String title, String folder, List<String> tags, List<Bitmap> pages) {
        synchronized (LOCK) {
            ensureLoaded(ctx);
            DocItem item = new DocItem();
            item.id = "doc_" + System.currentTimeMillis() + "_" + UUID.randomUUID().toString().substring(0, 6);
            item.title = (title == null || title.trim().isEmpty()) ? defaultTitle(ctx) : title.trim();
            item.created = System.currentTimeMillis();
            item.updated = item.created;
            item.folder = folder == null ? "" : folder;
            if (tags != null) item.tags.addAll(tags);
            if (indexReadFailed) return null;
            List<String> newFiles = writePagesToDir(ctx, item.id, pages);
            if (newFiles == null) {
                removeEmptyDocDir(ctx, item.id);
                return null;
            }
            item.pages = newFiles;
            docs.add(0, item);
            if (saveInternal(ctx)) return item;
            docs.remove(item);
            deletePageGeneration(ctx, item.id, newFiles);
            removeEmptyDocDir(ctx, item.id);
            return null;
        }
    }

    public static boolean updateDocPages(Context ctx, String docId, String newTitle, List<Bitmap> pages) {
        synchronized (LOCK) {
            ensureLoaded(ctx);
            DocItem item = getById(ctx, docId);
            if (item == null || indexReadFailed) return false;
            List<String> newFiles = writePagesToDir(ctx, item.id, pages);
            if (newFiles == null) return false;
            List<String> oldPages = item.pages;
            String oldTitle = item.title;
            long oldUpdated = item.updated;
            if (newTitle != null && !newTitle.trim().isEmpty()) item.title = newTitle.trim();
            item.pages = newFiles;
            item.updated = System.currentTimeMillis();
            if (saveInternal(ctx)) {
                // Keep previous page bytes in place. They are not a public undo/history feature.
                return true;
            }
            item.pages = oldPages;
            item.title = oldTitle;
            item.updated = oldUpdated;
            deletePageGeneration(ctx, docId, newFiles);
            return false;
        }
    }

    private static List<String> writePagesToDir(Context ctx, String docId, List<Bitmap> pages) {
        if (pages == null || pages.isEmpty()) return null;
        List<String> names = new ArrayList<>();
        String generation = UUID.randomUUID().toString();
        try {
            File dir = safeDocDir(ctx, docId);
            if (!dir.isDirectory() && !dir.mkdirs()) throw new IOException("Missing page directory");
            for (int i = 0; i < pages.size(); i++) {
                Bitmap bitmap = pages.get(i);
                if (bitmap == null) throw new IOException("Cannot save an unavailable page");
                String name = "p_" + i + "_" + generation + ".jpg";
                File target = new File(dir, name);
                if (!target.createNewFile()) throw new IOException("Page already exists");
                names.add(name);
                try (FileOutputStream out = new FileOutputStream(target)) {
                    if (!bitmap.compress(Bitmap.CompressFormat.JPEG, 90, out)) {
                        throw new IOException("The page could not be encoded");
                    }
                    out.getFD().sync();
                }
                if (target.length() == 0) throw new IOException("Page was empty");
            }
            return names;
        } catch (Exception error) {
            deletePageGeneration(ctx, docId, names);
            android.util.Log.w("CamLabDocumentStore", "Page generation could not be saved", error);
            return null;
        }
    }

    private static File safeDocDir(Context ctx, String docId) throws IOException {
        File root = new File(ctx.getFilesDir(), DOCS_DIR).getCanonicalFile();
        File dir = new File(root, docId).getCanonicalFile();
        if (!root.equals(dir.getParentFile()) || !docId.equals(dir.getName())) {
            throw new IOException("Invalid library directory");
        }
        return dir;
    }

    private static void deletePageGeneration(Context ctx, String docId, List<String> names) {
        try {
            File dir = safeDocDir(ctx, docId);
            for (String name : names) new File(dir, name).delete();
        } catch (IOException ignored) {
            // If a generated copy cannot be discarded, keep it rather than deleting an uncertain path.
        }
    }

    private static void removeEmptyDocDir(Context ctx, String docId) {
        try {
            File dir = safeDocDir(ctx, docId);
            String[] entries = dir.list();
            if (entries != null && entries.length == 0) dir.delete();
        } catch (IOException ignored) {
            // Nothing more to remove after a failed new save.
        }
    }

    public static void renameDoc(Context ctx, String id, String newTitle) {
        if (newTitle == null || newTitle.trim().isEmpty()) return;
        synchronized (LOCK) {
            ensureLoaded(ctx);
            DocItem d = getById(ctx, id);
            if (d != null) {
                d.title = newTitle.trim();
                d.updated = System.currentTimeMillis();
                saveInternal(ctx);
            }
        }
    }

    public static void moveDocToFolder(Context ctx, String id, String folder) {
        synchronized (LOCK) {
            ensureLoaded(ctx);
            DocItem d = getById(ctx, id);
            if (d != null) {
                d.folder = folder == null ? "" : folder;
                d.updated = System.currentTimeMillis();
                saveInternal(ctx);
            }
        }
    }

    public static void setDocTags(Context ctx, String id, List<String> tags) {
        synchronized (LOCK) {
            ensureLoaded(ctx);
            DocItem d = getById(ctx, id);
            if (d != null) {
                d.tags = tags == null ? new ArrayList<>() : new ArrayList<>(tags);
                d.updated = System.currentTimeMillis();
                saveInternal(ctx);
            }
        }
    }

    public static void setDocLocked(Context ctx, String id, boolean locked) {
        synchronized (LOCK) {
            ensureLoaded(ctx);
            DocItem d = getById(ctx, id);
            if (d != null) {
                d.locked = locked;
                d.updated = System.currentTimeMillis();
                saveInternal(ctx);
            }
        }
    }

    public static long getCacheSizeBytes(Context ctx) {
        if (ctx == null) return 0L;
        long total = folderSize(ctx.getCacheDir());
        File ext = ctx.getExternalCacheDir();
        if (ext != null && ext.exists()) total += folderSize(ext);
        return total;
    }

    public static long cleanAppCache(Context ctx) {
        if (ctx == null) return 0L;
        long before = getCacheSizeBytes(ctx);
        cleanDirContents(ctx.getCacheDir());
        File ext = ctx.getExternalCacheDir();
        if (ext != null && ext.exists()) cleanDirContents(ext);
        long after = getCacheSizeBytes(ctx);
        return Math.max(0L, before - after);
    }

    private static void cleanDirContents(File dir) {
        if (dir == null || !dir.exists() || !dir.isDirectory()) return;
        File[] children = dir.listFiles();
        if (children != null) {
            for (File c : children) deleteRecursive(c);
        }
    }

    public static void moveToTrash(Context ctx, String id) {
        synchronized (LOCK) {
            ensureLoaded(ctx);
            DocItem d = getById(ctx, id);
            if (d != null) {
                d.trashed = true;
                d.trashedAt = System.currentTimeMillis();
                saveInternal(ctx);
            }
        }
    }

    public static void restoreFromTrash(Context ctx, String id) {
        synchronized (LOCK) {
            ensureLoaded(ctx);
            DocItem d = getById(ctx, id);
            if (d != null) {
                d.trashed = false;
                d.trashedAt = 0L;
                saveInternal(ctx);
            }
        }
    }

    public static boolean deletePermanently(Context ctx, String id) {
        synchronized (LOCK) {
            ensureLoaded(ctx);
            DocItem target = getById(ctx, id);
            if (target == null || !target.trashed || indexReadFailed) return false;
            int position = docs.indexOf(target);
            docs.remove(position);
            if (!saveInternal(ctx)) {
                docs.add(position, target);
                return false;
            }
            return purgeDocumentDirectory(ctx, id);
        }
    }

    public static boolean emptyTrash(Context ctx) {
        synchronized (LOCK) {
            ensureLoaded(ctx);
            if (indexReadFailed) return false;
            List<DocItem> previous = new ArrayList<>(docs);
            List<DocItem> toRemove = new ArrayList<>();
            for (DocItem d : docs) {
                if (d.trashed) toRemove.add(d);
            }
            if (toRemove.isEmpty()) return true;
            docs.removeAll(toRemove);
            if (!saveInternal(ctx)) {
                docs.clear();
                docs.addAll(previous);
                return false;
            }
            boolean complete = true;
            for (DocItem d : toRemove) if (!purgeDocumentDirectory(ctx, d.id)) complete = false;
            return complete;
        }
    }

    private static boolean purgeDocumentDirectory(Context ctx, String docId) {
        try {
            File dir = safeDocDir(ctx, docId);
            if (!dir.exists()) return true;
            if (!dir.isDirectory()) return false;
            File[] children = dir.listFiles();
            if (children == null) return false;
            for (File child : children) {
                if (!dir.equals(child.getCanonicalFile().getParentFile())
                        || !child.getName().equals(child.getCanonicalFile().getName())
                        || !child.isFile() || !child.delete()) return false;
            }
            return dir.delete();
        } catch (IOException error) {
            return false;
        }
    }

    public static DocItem mergeDocs(Context ctx, List<String> docIds, String mergedTitle) {
        List<Bitmap> allPages = new ArrayList<>();
        for (String id : docIds) {
            DocItem item = getById(ctx, id);
            if (item == null || item.pages.isEmpty()) return null;
            for (String p : item.pages) {
                Bitmap b = loadPageBitmap(ctx, item.id, p, 1600);
                if (b == null) return null;
                allPages.add(b);
            }
        }
        if (allPages.isEmpty()) return null;
        return createDoc(ctx, mergedTitle, "", null, allPages);
    }

    public static List<Bitmap> loadAllPageBitmaps(Context ctx, DocItem doc, int maxDim) {
        List<Bitmap> out = new ArrayList<>();
        if (doc == null || doc.pages == null) return out;
        for (String p : doc.pages) {
            Bitmap b = loadPageBitmap(ctx, doc.id, p, maxDim);
            if (b != null) out.add(b);
        }
        return out;
    }

    public static Bitmap loadPageBitmap(Context ctx, String docId, String pageFileName, int maxDim) {
        File f = getPageFile(ctx, docId, pageFileName);
        if (!f.exists()) return null;
        try {
            BitmapFactory.Options bounds = new BitmapFactory.Options();
            bounds.inJustDecodeBounds = true;
            BitmapFactory.decodeFile(f.getAbsolutePath(), bounds);
            int sample = 1;
            while ((bounds.outWidth / sample) > maxDim * 2 || (bounds.outHeight / sample) > maxDim * 2) {
                sample *= 2;
            }
            BitmapFactory.Options opts = new BitmapFactory.Options();
            opts.inSampleSize = sample;
            opts.inPreferredConfig = Bitmap.Config.ARGB_8888;
            return BitmapFactory.decodeFile(f.getAbsolutePath(), opts);
        } catch (Exception e) {
            return null;
        }
    }

    public static Bitmap loadThumbnail(Context ctx, DocItem doc, int maxDim) {
        if (doc == null || doc.pages == null || doc.pages.isEmpty()) return null;
        return loadPageBitmap(ctx, doc.id, doc.pages.get(0), maxDim);
    }

    public static StorageStats getStorageStats(Context ctx) {
        synchronized (LOCK) {
            ensureLoaded(ctx);
            StorageStats s = new StorageStats();
            for (DocItem d : docs) {
                if (d.trashed) s.trashedDocCount++;
                else s.activeDocCount++;
                s.totalPages += d.pages != null ? d.pages.size() : 0;
            }
            s.totalBytes = folderSize(new File(ctx.getFilesDir(), DOCS_DIR))
                    + folderSize(NativePdfUtils.getExportsDir(ctx));
            return s;
        }
    }

    /**
     * Exports all camlab documents & folders into a portable .camlab.json backup file.
     */
    public static File exportBackupJson(Context ctx) throws Exception {
        synchronized (LOCK) {
            ensureLoaded(ctx);
            if (indexReadFailed) throw new IOException("লাইব্রেরি পুরোপুরি পড়া যায়নি। ব্যাকআপ তৈরি হয়নি।");
            JSONArray folderNames = new JSONArray();
            for (String name : folders) folderNames.put(name);
            File root = new File(ctx.getFilesDir(), DOCS_DIR).getCanonicalFile();
            List<LegacyBackupWriter.Entry> entries = new ArrayList<>();
            for (DocItem item : docs) {
                File directory = new File(root, item.id).getCanonicalFile();
                if (!root.equals(directory.getParentFile())) {
                    throw new IOException("লাইব্রেরির একটি ডকুমেন্টের অবস্থান যাচাই করা যায়নি।");
                }
                List<File> files = new ArrayList<>();
                for (String name : item.pages) {
                    File page = new File(directory, name).getCanonicalFile();
                    if (!directory.equals(page.getParentFile()) || !name.equals(page.getName())) {
                        throw new IOException("লাইব্রেরির একটি পেজের অবস্থান যাচাই করা যায়নি।");
                    }
                    files.add(page);
                }
                entries.add(new LegacyBackupWriter.Entry(item.toJson().toString(), files));
            }
            return LegacyBackupWriter.write(NativePdfUtils.getExportsDir(ctx),
                    System.currentTimeMillis(), folderNames.toString(), entries,
                    out -> new Base64OutputStream(out, Base64.NO_WRAP | Base64.NO_CLOSE));
        }
    }

    /**
     * Restores documents & folders from a .camlab.json backup Uri. Returns count of restored docs.
     */
    public static int importBackupJson(Context ctx, Uri uri) throws Exception {
        final JSONObject root;
        try (InputStream input = ctx.getContentResolver().openInputStream(uri)) {
            String archive = LegacyBackupRestore.readArchive(input);
            try (JsonReader reader = new JsonReader(new StringReader(archive))) {
                reader.setLenient(false);
                reader.skipValue();
                if (reader.peek() != JsonToken.END_DOCUMENT) throw new IOException("ব্যাকআপ JSON যাচাই করা যায়নি।");
            }
            root = new JSONObject(archive);
        }
        if (!"camlab".equals(root.opt("app")) || !Integer.valueOf(1).equals(root.opt("version"))) {
            throw new IOException("এটি সমর্থিত Cam Lab v1 ব্যাকআপ নয়।");
        }
        JSONArray archiveFolders = root.getJSONArray("folders");
        JSONArray archivedDocs = root.getJSONArray("docs");
        if (archiveFolders.length() > LegacyBackupRestore.MAX_DOCUMENTS
                || archivedDocs.length() > LegacyBackupRestore.MAX_DOCUMENTS) {
            throw new IOException("ব্যাকআপে সমর্থিত সংখ্যার চেয়ে বেশি ডকুমেন্ট বা ফোল্ডার আছে।");
        }

        List<String> folderNames = new ArrayList<>();
        for (int i = 0; i < archiveFolders.length(); i++) {
            folderNames.add(requiredText(archiveFolders.get(i), 250));
        }
        synchronized (LOCK) {
            ensureLoaded(ctx);
            if (indexReadFailed) throw new IOException("বর্তমান লাইব্রেরি পড়া যায়নি। রিস্টোর করা হয়নি।");
            File filesDir = ctx.getFilesDir();
            try (LegacyBackupRestore staged = new LegacyBackupRestore(filesDir, new File(filesDir, DOCS_DIR))) {
                Set<String> seenArchiveIds = new HashSet<>();
                Set<String> occupied = new HashSet<>();
                for (DocItem item : docs) occupied.add(item.id);
                List<String> newIds = new ArrayList<>();
                List<DocItem> imported = new ArrayList<>();
                int totalPages = 0;
                for (int i = 0; i < archivedDocs.length(); i++) {
                    JSONObject metadata = archivedDocs.getJSONObject(i);
                    String originalId = requiredText(metadata.get("id"), 128);
                    if (!LegacyBackupRestore.safeId(originalId) || !seenArchiveIds.add(originalId)) {
                        throw new IOException("ব্যাকআপের ডকুমেন্ট আইডি অবৈধ বা পুনরাবৃত্ত।");
                    }
                    requiredText(metadata.get("title"), 1024);
                    Object locked = metadata.get("locked"), trashed = metadata.get("trashed");
                    if (!(locked instanceof Boolean) || !(trashed instanceof Boolean)) {
                        throw new IOException("ব্যাকআপের লক বা ট্র্যাশের তথ্য যাচাই করা যায়নি।");
                    }
                    if (Boolean.TRUE.equals(locked) && getMasterPin(ctx).isEmpty()) {
                        throw new IOException("লক করা ডকুমেন্ট রিস্টোরের আগে নতুন মাস্টার পিন সেট করুন।");
                    }
                    JSONArray names = metadata.getJSONArray("pages");
                    JSONArray images = metadata.getJSONArray("pageDataB64");
                    totalPages += names.length();
                    if (names.length() == 0 || names.length() != images.length()
                            || totalPages > LegacyBackupRestore.MAX_PAGES) {
                        throw new IOException("ব্যাকআপের পেজ অসম্পূর্ণ বা সীমার বাইরে। কিছু রিস্টোর হয়নি।");
                    }
                    DocItem item = DocItem.fromJson(metadata);
                    String id = originalId;
                    while (occupied.contains(id) || staged.targetExists(id)) id = "doc_" + UUID.randomUUID();
                    item.id = id;
                    staged.stageDocument(id);
                    List<String> pageFiles = new ArrayList<>();
                    for (int page = 0; page < names.length(); page++) {
                        String name = requiredText(names.get(page), 184);
                        Object encoded = images.get(page);
                        if (!(encoded instanceof String)) throw new IOException("ব্যাকআপের একটি পেজ পড়া যায়নি।");
                        byte[] decoded = decodeBackupPage((String) encoded);
                        staged.stagePage(id, name, decoded);
                        pageFiles.add(name);
                    }
                    item.pages = pageFiles;
                    occupied.add(id);
                    newIds.add(id);
                    imported.add(item);
                }
                List<String> oldFolders = new ArrayList<>(folders);
                staged.commit(newIds, () -> {
                    for (String name : folderNames) if (!folders.contains(name)) folders.add(name);
                    docs.addAll(0, imported);
                    if (saveInternal(ctx)) return true;
                    docs.removeAll(imported);
                    folders.clear();
                    folders.addAll(oldFolders);
                    return false;
                });
                return imported.size();
            }
        }
    }

    private static String requiredText(Object value, int limit) throws IOException {
        if (!(value instanceof String)) throw new IOException("ব্যাকআপের তথ্য যাচাই করা যায়নি।");
        String text = (String) value;
        if (text.trim().isEmpty() || text.length() > limit) throw new IOException("ব্যাকআপের তথ্য সীমার বাইরে।");
        return text;
    }

    private static byte[] decodeBackupPage(String value) throws IOException {
        if (value.length() < 8 || (value.length() & 3) != 0
                || (long) value.length() > 4L * ((LegacyBackupRestore.MAX_PAGE + 2) / 3)) {
            throw new IOException("ব্যাকআপের পেজের আকার সমর্থিত নয়।");
        }
        int end = value.length();
        if (value.charAt(end - 1) == '=') end--;
        if (value.charAt(end - 1) == '=') end--;
        for (int i = 0; i < end; i++) {
            char c = value.charAt(i);
            if (!(c >= 'A' && c <= 'Z') && !(c >= 'a' && c <= 'z')
                    && !(c >= '0' && c <= '9') && c != '+' && c != '/') {
                throw new IOException("ব্যাকআপের একটি পেজ ক্ষতিগ্রস্ত।");
            }
        }
        byte[] data;
        try { data = Base64.decode(value, Base64.DEFAULT); }
        catch (IllegalArgumentException error) { throw new IOException("ব্যাকআপের একটি পেজ ক্ষতিগ্রস্ত।", error); }
        if (data.length < 8 || data.length > LegacyBackupRestore.MAX_PAGE
                || (data[0] & 255) != 255 || (data[1] & 255) != 216
                || (data[data.length - 2] & 255) != 255 || (data[data.length - 1] & 255) != 217) {
            throw new IOException("ব্যাকআপের একটি সম্পূর্ণ JPEG পেজ পাওয়া যায়নি।");
        }
        BitmapFactory.Options dimensions = new BitmapFactory.Options();
        dimensions.inJustDecodeBounds = true;
        BitmapFactory.decodeByteArray(data, 0, data.length, dimensions);
        if (dimensions.outWidth <= 0 || dimensions.outHeight <= 0
                || (long) dimensions.outWidth * dimensions.outHeight > 40_000_000L) {
            throw new IOException("ব্যাকআপের JPEG পেজ খোলা যায়নি।");
        }
        BitmapFactory.Options sample = new BitmapFactory.Options();
        sample.inSampleSize = 1;
        while (Math.max(dimensions.outWidth, dimensions.outHeight) / sample.inSampleSize > 512) {
            sample.inSampleSize *= 2;
        }
        Bitmap decoded = BitmapFactory.decodeByteArray(data, 0, data.length, sample);
        if (decoded == null) throw new IOException("ব্যাকআপের JPEG পেজ খোলা যায়নি।");
        decoded.recycle();
        return data;
    }

    private static void deleteRecursive(File f) {
        if (f == null || !f.exists()) return;
        if (f.isDirectory()) {
            File[] children = f.listFiles();
            if (children != null) {
                for (File c : children) deleteRecursive(c);
            }
        }
        f.delete();
    }

    private static long folderSize(File f) {
        if (f == null || !f.exists()) return 0L;
        if (f.isFile()) return f.length();
        long sum = 0L;
        File[] children = f.listFiles();
        if (children != null) {
            for (File c : children) sum += folderSize(c);
        }
        return sum;
    }

    private static byte[] readAllBytes(InputStream is) throws Exception {
        ByteArrayOutputStream baos = new ByteArrayOutputStream();
        byte[] buf = new byte[8192];
        int n;
        while ((n = is.read(buf)) > 0) baos.write(buf, 0, n);
        return baos.toByteArray();
    }
}
