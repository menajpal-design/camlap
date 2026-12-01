package com.camlab.studio;

import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;
import android.content.SharedPreferences;
import android.database.Cursor;
import android.graphics.Bitmap;
import android.graphics.Color;
import android.net.Uri;
import android.os.Bundle;
import android.provider.OpenableColumns;
import android.speech.tts.TextToSpeech;
import android.view.View;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.ImageView;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import androidx.activity.result.ActivityResultLauncher;
import androidx.activity.result.contract.ActivityResultContracts;
import androidx.appcompat.app.AlertDialog;
import androidx.appcompat.app.AppCompatActivity;

import java.io.BufferedReader;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/**
 * Built-in Offline Document Reader for camlab (Android).
 * Reads saved camlab documents as well as local PDF, TXT, HTML, CSV, MD, and Image files
 * with Day/Sepia/Dark themes, Zoom, Bookmarks, Text Search/Copy, and Offline TTS Read Aloud.
 */
public class DocumentReaderActivity extends AppCompatActivity {

    public static final String EXTRA_DOC_ID = "reader_doc_id";

    private View readerRoot;
    private View readerContentWrap;
    private ScrollView imgScroll;
    private ScrollView textScroll;
    private ImageView ivPage;
    private TextView tvText;
    private TextView tvEmpty;
    private TextView tvTitle;
    private TextView tvPageInfo;
    private TextView tvZoomPct;
    private Button btnBookmark;
    private Button btnTts;
    private Button btnThemeDay, btnThemeSepia, btnThemeDark;

    private final List<Bitmap> pages = new ArrayList<>();
    private String loadedText = "";
    private boolean textMode = false;
    private int currentPage = 0;
    private int zoomPct = 100;
    private String activeKey = "default";
    private boolean ttsReady = false;
    private boolean isSpeaking = false;
    private TextToSpeech tts;

    private final ExecutorService executor = Executors.newSingleThreadExecutor();
    private ActivityResultLauncher<String[]> openDocLauncher;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_document_reader);

        readerRoot = findViewById(R.id.reader_root);
        readerContentWrap = findViewById(R.id.reader_content_wrap);
        imgScroll = findViewById(R.id.reader_img_scroll);
        textScroll = findViewById(R.id.reader_text_scroll);
        ivPage = findViewById(R.id.iv_reader_page);
        tvText = findViewById(R.id.tv_reader_text);
        tvEmpty = findViewById(R.id.tv_reader_empty);
        tvTitle = findViewById(R.id.tv_reader_title);
        tvPageInfo = findViewById(R.id.tv_reader_page_info);
        tvZoomPct = findViewById(R.id.tv_zoom_pct);
        btnBookmark = findViewById(R.id.btn_reader_bookmark);
        btnTts = findViewById(R.id.btn_reader_tts);
        btnThemeDay = findViewById(R.id.btn_theme_day);
        btnThemeSepia = findViewById(R.id.btn_theme_sepia);
        btnThemeDark = findViewById(R.id.btn_theme_dark);

        tts = new TextToSpeech(this, status -> {
            if (status == TextToSpeech.SUCCESS) {
                int r = tts.setLanguage(new Locale("bn", "BD"));
                if (r == TextToSpeech.LANG_MISSING_DATA || r == TextToSpeech.LANG_NOT_SUPPORTED) {
                    tts.setLanguage(Locale.US);
                }
                ttsReady = true;
            }
        });

        openDocLauncher = registerForActivityResult(new ActivityResultContracts.OpenDocument(), uri -> {
            if (uri != null) loadExternalFile(uri);
        });

        findViewById(R.id.btn_reader_back).setOnClickListener(v -> finish());
        findViewById(R.id.btn_reader_open).setOnClickListener(v ->
                openDocLauncher.launch(new String[]{"application/pdf", "image/*", "text/*", "*/*"}));

        btnBookmark.setOnClickListener(v -> toggleBookmark());
        btnThemeDay.setOnClickListener(v -> applyTheme(0));
        btnThemeSepia.setOnClickListener(v -> applyTheme(1));
        btnThemeDark.setOnClickListener(v -> applyTheme(2));

        findViewById(R.id.btn_zoom_out).setOnClickListener(v -> changeZoom(-20));
        findViewById(R.id.btn_zoom_in).setOnClickListener(v -> changeZoom(20));
        findViewById(R.id.btn_reader_prev).setOnClickListener(v -> stepPage(-1));
        findViewById(R.id.btn_reader_next).setOnClickListener(v -> stepPage(1));
        btnTts.setOnClickListener(v -> toggleReadAloud());
        findViewById(R.id.btn_reader_extract).setOnClickListener(v -> showTextDialog());

        applyTheme(0);

        String docId = getIntent().getStringExtra(EXTRA_DOC_ID);
        if (docId != null && !docId.isEmpty()) {
            loadSavedDoc(docId);
        } else {
            refreshUi();
        }
    }

    private void loadSavedDoc(String docId) {
        DocumentStore.DocItem doc = DocumentStore.getById(this, docId);
        if (doc == null) {
            Toast.makeText(this, "ডকুমেন্ট পাওয়া যায়নি", Toast.LENGTH_SHORT).show();
            return;
        }
        activeKey = "doc_" + doc.id;
        tvTitle.setText("📖 " + doc.title);
        Toast.makeText(this, "📖 ডকুমেন্ট লোড হচ্ছে...", Toast.LENGTH_SHORT).show();
        executor.execute(() -> {
            List<Bitmap> loaded = DocumentStore.loadAllPageBitmaps(this, doc, 1800);
            runOnUiThread(() -> {
                pages.clear();
                pages.addAll(loaded);
                textMode = false;
                loadedText = "";
                int savedBm = getBookmarkedPage();
                currentPage = (savedBm >= 0 && savedBm < pages.size()) ? savedBm : 0;
                refreshUi();
            });
        });
    }

    private void loadExternalFile(Uri uri) {
        String displayName = queryFileName(uri);
        String mime = getContentResolver().getType(uri);
        String lower = displayName.toLowerCase(Locale.US);
        activeKey = "file_" + displayName;
        tvTitle.setText("📖 " + displayName);
        Toast.makeText(this, "📂 ফাইল খোলা হচ্ছে...", Toast.LENGTH_SHORT).show();

        executor.execute(() -> {
            if ((mime != null && mime.contains("pdf")) || lower.endsWith(".pdf")) {
                List<Bitmap> pdfPages = NativePdfUtils.renderPdfPagesFromUri(this, uri);
                runOnUiThread(() -> {
                    if (pdfPages.isEmpty()) {
                        Toast.makeText(this, "PDF পেজ পড়া যায়নি", Toast.LENGTH_SHORT).show();
                        return;
                    }
                    pages.clear();
                    pages.addAll(pdfPages);
                    textMode = false;
                    loadedText = "";
                    currentPage = 0;
                    refreshUi();
                });
            } else if ((mime != null && mime.startsWith("image/"))
                    || lower.endsWith(".jpg") || lower.endsWith(".jpeg") || lower.endsWith(".png") || lower.endsWith(".webp")) {
                Bitmap bmp = NativeImageUtils.loadBitmapSafe(this, uri, 2000);
                runOnUiThread(() -> {
                    if (bmp == null) {
                        Toast.makeText(this, "ছবি পড়া যায়নি", Toast.LENGTH_SHORT).show();
                        return;
                    }
                    pages.clear();
                    pages.add(bmp);
                    textMode = false;
                    loadedText = "";
                    currentPage = 0;
                    refreshUi();
                });
            } else {
                StringBuilder sb = new StringBuilder();
                try (InputStream is = getContentResolver().openInputStream(uri);
                     BufferedReader br = new BufferedReader(new InputStreamReader(is, StandardCharsets.UTF_8))) {
                    String line;
                    int chars = 0;
                    while ((line = br.readLine()) != null && chars < 200000) {
                        sb.append(line).append('\n');
                        chars += line.length();
                    }
                } catch (Exception ignored) {}
                String raw = sb.toString();
                if (lower.endsWith(".html") || lower.endsWith(".htm") || lower.endsWith(".doc")) {
                    raw = android.text.Html.fromHtml(raw, android.text.Html.FROM_HTML_MODE_LEGACY).toString();
                }
                final String finalTxt = raw.trim().isEmpty() ? "ফাইল থেকে টেক্সট পড়া যায়নি।" : raw;
                runOnUiThread(() -> {
                    pages.clear();
                    textMode = true;
                    loadedText = finalTxt;
                    currentPage = 0;
                    refreshUi();
                });
            }
        });
    }

    private String queryFileName(Uri uri) {
        try (Cursor c = getContentResolver().query(uri, null, null, null, null)) {
            if (c != null && c.moveToFirst()) {
                int idx = c.getColumnIndex(OpenableColumns.DISPLAY_NAME);
                if (idx >= 0) return c.getString(idx);
            }
        } catch (Exception ignored) {}
        String last = uri.getLastPathSegment();
        return last != null ? last : "Document";
    }

    private void applyTheme(int theme) {
        int bg = theme == 1 ? Color.parseColor("#F5ECD7") : (theme == 2 ? Color.parseColor("#0F172A") : Color.WHITE);
        int fg = theme == 1 ? Color.parseColor("#3B2F2F") : (theme == 2 ? Color.parseColor("#F1F5F9") : Color.parseColor("#0F172A"));
        readerRoot.setBackgroundColor(bg);
        readerContentWrap.setBackgroundColor(bg);
        tvText.setTextColor(fg);
        btnThemeDay.setBackgroundResource(theme == 0 ? R.drawable.bg_pill_teal : R.drawable.bg_pill_dark);
        btnThemeSepia.setBackgroundResource(theme == 1 ? R.drawable.bg_pill_teal : R.drawable.bg_pill_dark);
        btnThemeDark.setBackgroundResource(theme == 2 ? R.drawable.bg_pill_teal : R.drawable.bg_pill_dark);
    }

    private void changeZoom(int delta) {
        zoomPct = Math.max(60, Math.min(240, zoomPct + delta));
        tvZoomPct.setText(zoomPct + "%");
        if (textMode) {
            tvText.setTextSize(15f * (zoomPct / 100f));
        } else if (!pages.isEmpty()) {
            applyImageZoom();
        }
    }

    private void applyImageZoom() {
        int baseW = Math.max(320, getResources().getDisplayMetrics().widthPixels - 24);
        int targetW = Math.round(baseW * (zoomPct / 100f));
        ViewGroup.LayoutParams lp = ivPage.getLayoutParams();
        lp.width = targetW;
        lp.height = ViewGroup.LayoutParams.WRAP_CONTENT;
        ivPage.setLayoutParams(lp);
    }

    private void stepPage(int delta) {
        if (textMode || pages.isEmpty()) return;
        currentPage = Math.max(0, Math.min(pages.size() - 1, currentPage + delta));
        refreshUi();
    }

    private int getBookmarkedPage() {
        SharedPreferences sp = getSharedPreferences("camlab_reader_bookmarks", MODE_PRIVATE);
        return sp.getInt(activeKey, -1);
    }

    private void toggleBookmark() {
        SharedPreferences sp = getSharedPreferences("camlab_reader_bookmarks", MODE_PRIVATE);
        int curBm = sp.getInt(activeKey, -1);
        if (curBm == currentPage) {
            sp.edit().remove(activeKey).apply();
            Toast.makeText(this, "বুকমার্ক সরানো হয়েছে", Toast.LENGTH_SHORT).show();
        } else {
            sp.edit().putInt(activeKey, currentPage).apply();
            Toast.makeText(this, "🔖 পেজ " + (currentPage + 1) + " বুকমার্ক করা হয়েছে!", Toast.LENGTH_SHORT).show();
        }
        updateBookmarkUi();
    }

    private void updateBookmarkUi() {
        boolean isBm = getBookmarkedPage() == currentPage && (!pages.isEmpty() || textMode);
        btnBookmark.setBackgroundResource(isBm ? R.drawable.bg_pill_teal : R.drawable.bg_pill_dark);
    }

    private void refreshUi() {
        if (textMode) {
            tvEmpty.setVisibility(View.GONE);
            imgScroll.setVisibility(View.GONE);
            textScroll.setVisibility(View.VISIBLE);
            tvText.setText(loadedText);
            tvText.setTextSize(15f * (zoomPct / 100f));
            tvPageInfo.setText("টেক্সট মোড");
        } else if (!pages.isEmpty()) {
            tvEmpty.setVisibility(View.GONE);
            textScroll.setVisibility(View.GONE);
            imgScroll.setVisibility(View.VISIBLE);
            ivPage.setImageBitmap(pages.get(currentPage));
            applyImageZoom();
            tvPageInfo.setText("পেজ " + (currentPage + 1) + " / " + pages.size());
        } else {
            tvEmpty.setVisibility(View.VISIBLE);
            imgScroll.setVisibility(View.GONE);
            textScroll.setVisibility(View.GONE);
            tvPageInfo.setText("পেজ 0 / 0");
        }
        updateBookmarkUi();
    }

    private void toggleReadAloud() {
        if (isSpeaking && tts != null) {
            tts.stop();
            isSpeaking = false;
            btnTts.setText("🔊 শুনুন");
            return;
        }
        if (!ttsReady) {
            Toast.makeText(this, "TTS ভয়েস ইঞ্জিন প্রস্তুত হচ্ছে...", Toast.LENGTH_SHORT).show();
            return;
        }
        if (textMode) {
            speakText(loadedText);
        } else if (!pages.isEmpty()) {
            Toast.makeText(this, "🔤 পেজ থেকে লেখা পড়া হচ্ছে...", Toast.LENGTH_SHORT).show();
            final Bitmap pageBmp = pages.get(currentPage);
            executor.execute(() -> {
                String txt = NativeImageUtils.extractTextOCR(pageBmp);
                runOnUiThread(() -> speakText(txt));
            });
        } else {
            Toast.makeText(this, "আগে একটি ডকুমেন্ট খুলুন", Toast.LENGTH_SHORT).show();
        }
    }

    private void speakText(String text) {
        if (text == null || text.trim().isEmpty()) {
            Toast.makeText(this, "পড়ার মতো কোনো লেখা পাওয়া যায়নি", Toast.LENGTH_SHORT).show();
            return;
        }
        String chunk = text.length() > 3500 ? text.substring(0, 3500) : text;
        isSpeaking = true;
        btnTts.setText("⏹️ থামুন");
        tts.speak(chunk, TextToSpeech.QUEUE_FLUSH, null, "camlab_tts");
    }

    private void showTextDialog() {
        if (textMode) {
            openTextCopyAlert(loadedText);
        } else if (!pages.isEmpty()) {
            Toast.makeText(this, "🔤 OCR টেক্সট বের করা হচ্ছে...", Toast.LENGTH_SHORT).show();
            final Bitmap pageBmp = pages.get(currentPage);
            executor.execute(() -> {
                String txt = NativeImageUtils.extractTextOCR(pageBmp);
                runOnUiThread(() -> openTextCopyAlert(txt));
            });
        } else {
            Toast.makeText(this, "আগে একটি ডকুমেন্ট খুলুন", Toast.LENGTH_SHORT).show();
        }
    }

    private void openTextCopyAlert(String txt) {
        String msg = (txt == null || txt.trim().isEmpty()) ? "কোনো স্পষ্ট লেখা পাওয়া যায়নি।" : txt.trim();
        new AlertDialog.Builder(this)
                .setTitle("🔍 ডকুমেন্ট টেক্সট")
                .setMessage(msg)
                .setPositiveButton("📋 কপি", (d, w) -> {
                    ClipboardManager cm = (ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE);
                    if (cm != null) {
                        cm.setPrimaryClip(ClipData.newPlainText("camlab Reader", msg));
                        Toast.makeText(this, "✅ টেক্সট কপি হয়েছে!", Toast.LENGTH_SHORT).show();
                    }
                })
                .setNegativeButton("বন্ধ", null)
                .show();
    }

    @Override
    protected void onDestroy() {
        super.onDestroy();
        if (tts != null) {
            tts.stop();
            tts.shutdown();
        }
        executor.shutdown();
    }
}
