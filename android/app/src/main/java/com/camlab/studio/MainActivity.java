package com.camlab.studio;

import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Typeface;
import android.net.Uri;
import android.os.Bundle;
import android.text.Editable;
import android.text.InputType;
import android.text.TextUtils;
import android.text.TextWatcher;
import android.view.Gravity;
import android.view.View;
import android.widget.Button;
import android.widget.EditText;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.PopupMenu;
import android.widget.ProgressBar;
import android.widget.TextView;
import android.widget.Toast;

import androidx.activity.result.ActivityResultLauncher;
import androidx.activity.result.contract.ActivityResultContracts;
import androidx.appcompat.app.AlertDialog;
import androidx.appcompat.app.AppCompatActivity;
import androidx.appcompat.widget.SwitchCompat;
import androidx.core.content.ContextCompat;

import java.io.File;
import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Date;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/**
 * camlab Main Shell Activity:
 * 4-tab navigation (Home, Files, Tools, Me) + raised center Camera FAB.
 */
public class MainActivity extends AppCompatActivity {

    private static final String PREFS_NAME = "camlab_prefs";
    private static final String[] FILTER_NAMES = new String[]{
            "আসল", "ম্যাজিক", "B&W", "B&W 2", "গ্রে", "উজ্জ্বল", "অটো"
    };

    private View tabHome, tabFiles, tabTools, tabMe;
    private TextView navHome, navFiles, navTools, navMe;
    private int activeTab = 0;
    private static final String STATE_TAB = "camlab.selected_tab";

    // Home views
    private View searchBarContainer;
    private EditText etHomeSearch;
    private Button btnHomeSort, btnHomeViewToggle, btnHomeSelect;
    private LinearLayout homeDocsContainer;
    private View homeEmptyState;
    private View selectActionBar;

    private String searchQuery = "";
    private int sortMode = 0; // 0=newest, 1=oldest, 2=A-Z, 3=Z-A
    private boolean homeGridMode = false;
    private boolean selectMode = false;
    private final Set<String> selectedDocIds = new HashSet<>();

    // Files views
    private LinearLayout filesFoldersContainer;
    private LinearLayout filesDocsContainer;
    private TextView tvFilesActiveTitle;
    private Button btnEmptyTrash;
    private String filesFilterType = "all"; // all, folder, tag, trash
    private String filesFilterValue = "";

    // Tools views
    private LinearLayout toolsGroupsContainer;

    // Me views
    private TextView tvMeName, tvMeStorage, tvMeCacheSize, tvPrefFilterVal, tvPrefPdfSizeVal, tvPrefPdfQualityVal;
    private TextView tvPrefDocPrefixVal, tvPrefMasterPinVal;
    private ProgressBar pbMeStorage;
    private SwitchCompat switchAutoCrop, switchAutoCapture;
    private Bitmap cachedLockedThumb;

    private final ExecutorService executor = Executors.newSingleThreadExecutor();

    private ActivityResultLauncher<Intent> cameraFabLauncher;
    private ActivityResultLauncher<String> backupRestoreLauncher;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        NativeImageUtils.ensureOpenCV();
        AiDocumentDetector.warmUpAsync(this);
        DocumentStore.ensureLoaded(this);
        setContentView(R.layout.activity_main);

        bindViews();
        registerLaunchers();
        setupBottomNav();
        setupHomeTab();
        setupFilesTab();
        setupToolsTab();
        setupMeTab();

        switchTab(savedInstanceState == null ? 0 : savedInstanceState.getInt(STATE_TAB, 0));
    }

    @Override
    protected void onSaveInstanceState(Bundle state) {
        state.putInt(STATE_TAB, activeTab);
        super.onSaveInstanceState(state);
    }

    @Override
    protected void onResume() {
        super.onResume();
        DocumentStore.reload(this);
        refreshHomeDocs();
        refreshFilesTab();
        refreshMeTab();
    }

    private void bindViews() {
        tabHome = findViewById(R.id.tab_home);
        tabFiles = findViewById(R.id.tab_files);
        tabTools = findViewById(R.id.tab_tools);
        tabMe = findViewById(R.id.tab_me);

        navHome = findViewById(R.id.btn_nav_home);
        navFiles = findViewById(R.id.btn_nav_files);
        navTools = findViewById(R.id.btn_nav_tools);
        navMe = findViewById(R.id.btn_nav_me);

        searchBarContainer = findViewById(R.id.search_bar_container);
        etHomeSearch = findViewById(R.id.et_home_search);
        btnHomeSort = findViewById(R.id.btn_home_sort);
        btnHomeViewToggle = findViewById(R.id.btn_home_view_toggle);
        btnHomeSelect = findViewById(R.id.btn_home_select);
        homeDocsContainer = findViewById(R.id.home_docs_container);
        homeEmptyState = findViewById(R.id.home_empty_state);
        selectActionBar = findViewById(R.id.select_action_bar);

        filesFoldersContainer = findViewById(R.id.files_folders_container);
        filesDocsContainer = findViewById(R.id.files_docs_container);
        tvFilesActiveTitle = findViewById(R.id.tv_files_active_title);
        btnEmptyTrash = findViewById(R.id.btn_empty_trash);

        toolsGroupsContainer = findViewById(R.id.tools_groups_container);

        tvMeName = findViewById(R.id.tv_me_name);
        tvMeStorage = findViewById(R.id.tv_me_storage);
        tvMeCacheSize = findViewById(R.id.tv_me_cache_size);
        pbMeStorage = findViewById(R.id.pb_me_storage);
        tvPrefFilterVal = findViewById(R.id.tv_pref_filter_val);
        tvPrefPdfSizeVal = findViewById(R.id.tv_pref_pdf_size_val);
        tvPrefPdfQualityVal = findViewById(R.id.tv_pref_pdf_quality_val);
        tvPrefDocPrefixVal = findViewById(R.id.tv_pref_doc_prefix_val);
        tvPrefMasterPinVal = findViewById(R.id.tv_pref_master_pin_val);
        switchAutoCrop = findViewById(R.id.switch_pref_autocrop);
        switchAutoCapture = findViewById(R.id.switch_pref_autocapture);
    }

    private void registerLaunchers() {
        cameraFabLauncher = registerForActivityResult(
                new ActivityResultContracts.StartActivityForResult(),
                res -> {
                    if (res.getResultCode() != RESULT_OK || res.getData() == null) return;
                    handleCameraResult(res.getData());
                }
        );

        backupRestoreLauncher = registerForActivityResult(
                new ActivityResultContracts.GetContent(),
                uri -> {
                    if (uri == null) return;
                    executor.execute(() -> {
                        try {
                            int count = DocumentStore.importBackupJson(this, uri);
                            runOnUiThread(() -> {
                                Toast.makeText(this, "✅ " + count + "টি ডকুমেন্ট রিস্টোর হয়েছে!", Toast.LENGTH_LONG).show();
                                refreshHomeDocs();
                                refreshFilesTab();
                                refreshMeTab();
                            });
                        } catch (Exception e) {
                            runOnUiThread(() -> Toast.makeText(this, "রিস্টোর ব্যর্থ: " + e.getMessage(), Toast.LENGTH_LONG).show());
                        }
                    });
                }
        );
    }

    private void handleCameraResult(Intent data) {
        String mode = data.getStringExtra(InAppCameraActivity.EXTRA_SCAN_MODE);
        if (mode == null) mode = "doc";

        ArrayList<String> uris = data.getStringArrayListExtra(InAppCameraActivity.EXTRA_BATCH_URIS);
        if (uris == null || uris.isEmpty()) {
            uris = new ArrayList<>();
            if (data.getData() != null) uris.add(data.getData().toString());
        }
        if (uris.isEmpty()) return;

        if ("id_front".equals(mode) || "id_back".equals(mode) || "passport".equals(mode)) {
            startActivity(new Intent(this, "passport".equals(mode)
                    ? PassportStudioActivity.class : IdCardActivity.class)
                    .setData(Uri.parse(uris.get(0)))
                    .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
                    .putExtra(InAppCameraActivity.EXTRA_SCAN_MODE, mode)
                    .putExtra(InAppCameraActivity.EXTRA_SINGLE_QUAD,
                            data.getStringExtra(InAppCameraActivity.EXTRA_SINGLE_QUAD)));
        } else if ("qr".equals(mode)) {
            Uri first = Uri.parse(uris.get(0));
            executor.execute(() -> {
                Bitmap bmp = NativeImageUtils.loadBitmapSafe(this, first, 1200);
                String decoded = NativeImageUtils.decodeQrFromBitmap(bmp);
                if (decoded != null && !decoded.trim().isEmpty()) {
                    OcrActivity.recordQrHistory(this, "স্ক্যান", decoded);
                }
                runOnUiThread(() -> {
                    String msg = decoded.isEmpty() ? "কোনো QR বা বারকোড শনাক্ত হয়নি।" : decoded;
                    new AlertDialog.Builder(this)
                            .setTitle("📱 QR কোড ফলাফল")
                            .setMessage(msg)
                            .setPositiveButton("📋 কপি", (d, w) -> copyToClipboard(msg))
                            .setNegativeButton("বন্ধ", null)
                            .show();
                });
            });
        } else if ("count".equals(mode)) {
            Intent ci = new Intent(this, CountObjectsActivity.class);
            ci.putExtra(CountObjectsActivity.EXTRA_IMAGE_URI, uris.get(0));
            startActivity(ci);
        } else if ("ocr".equals(mode) || "word".equals(mode) || "excel".equals(mode)) {
            final String targetMode = mode;
            Uri first = Uri.parse(uris.get(0));
            Toast.makeText(this, "🔤 টেক্সট পড়া হচ্ছে...", Toast.LENGTH_SHORT).show();
            executor.execute(() -> {
                Bitmap bmp = NativeImageUtils.loadBitmapSafe(this, first, 1600);
                String text = NativeImageUtils.extractTextOCR(bmp);
                runOnUiThread(() -> {
                    String msg = text.trim().isEmpty() ? "কোনো স্পষ্ট লেখা পাওয়া যায়নি।" : text.trim();
                    if ("word".equals(targetMode)) {
                        exportQuickWord(msg);
                    } else if ("excel".equals(targetMode)) {
                        exportQuickExcel(msg);
                    } else {
                        new AlertDialog.Builder(this)
                                .setTitle("🔤 OCR টেক্সট")
                                .setMessage(msg)
                                .setPositiveButton("📋 কপি", (d, w) -> copyToClipboard(msg))
                                .setNeutralButton("📝 Word", (d, w) -> exportQuickWord(msg))
                                .setNegativeButton("বন্ধ", null)
                                .show();
                    }
                });
            });
        } else {
            Intent intent = new Intent(this, DocScannerActivity.class);
            intent.putStringArrayListExtra(DocScannerActivity.EXTRA_INITIAL_URIS, uris);
            ArrayList<String> quads = data.getStringArrayListExtra(InAppCameraActivity.EXTRA_BATCH_QUADS);
            if (quads == null || quads.isEmpty()) {
                String sq = data.getStringExtra(InAppCameraActivity.EXTRA_SINGLE_QUAD);
                if (sq != null && !sq.isEmpty()) {
                    quads = new ArrayList<>();
                    quads.add(sq);
                }
            }
            if (quads != null && !quads.isEmpty()) {
                intent.putStringArrayListExtra(DocScannerActivity.EXTRA_INITIAL_QUADS, quads);
            }
            intent.putExtra(DocScannerActivity.EXTRA_SCAN_MODE, mode);
            startActivity(intent);
        }
    }

    private void exportQuickWord(String text) {
        executor.execute(() -> {
            try {
                String name = "camlab_Word_" + System.currentTimeMillis() + ".docx";
                File f = NativePdfUtils.exportToWordDocx(this, "camlab Document", text, name);
                runOnUiThread(() -> {
                    Toast.makeText(this, "✅ Word সেভ হয়েছে: " + name, Toast.LENGTH_LONG).show();
                    NativePdfUtils.shareFile(this, f, NativeOfficeWriter.DOCX);
                });
            } catch (Exception e) {
                runOnUiThread(() -> Toast.makeText(this, "Office ফাইল সংরক্ষণ করা যায়নি", Toast.LENGTH_LONG).show());
            }
        });
    }

    private void exportQuickExcel(String text) {
        executor.execute(() -> {
            try {
                String name = "camlab_Excel_" + System.currentTimeMillis() + ".xlsx";
                File f = NativePdfUtils.exportToExcelXlsx(this, text, name);
                runOnUiThread(() -> {
                    Toast.makeText(this, "✅ Excel XLSX সেভ হয়েছে: " + name, Toast.LENGTH_LONG).show();
                    NativePdfUtils.shareFile(this, f, NativeOfficeWriter.XLSX);
                });
            } catch (Exception e) {
                runOnUiThread(() -> Toast.makeText(this, "Office ফাইল সংরক্ষণ করা যায়নি", Toast.LENGTH_LONG).show());
            }
        });
    }

    private void copyToClipboard(String text) {
        ClipboardManager cm = (ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE);
        if (cm != null) {
            cm.setPrimaryClip(ClipData.newPlainText("camlab", text));
            Toast.makeText(this, "📋 কপি করা হয়েছে!", Toast.LENGTH_SHORT).show();
        }
    }

    private void launchCameraWithMode(String mode) {
        Intent i = new Intent(this, InAppCameraActivity.class);
        i.putExtra(InAppCameraActivity.EXTRA_SCAN_MODE, mode);
        cameraFabLauncher.launch(i);
    }

    private void setupBottomNav() {
        navHome.setOnClickListener(v -> switchTab(0));
        navFiles.setOnClickListener(v -> switchTab(1));
        navTools.setOnClickListener(v -> switchTab(2));
        navMe.setOnClickListener(v -> switchTab(3));
        findViewById(R.id.btn_nav_camera_fab).setOnClickListener(v -> launchCameraWithMode("doc"));
        findViewById(R.id.btn_home_first_scan).setOnClickListener(v -> launchCameraWithMode("doc"));
    }

    private void switchTab(int idx) {
        activeTab = idx;
        tabHome.setVisibility(idx == 0 ? View.VISIBLE : View.GONE);
        tabFiles.setVisibility(idx == 1 ? View.VISIBLE : View.GONE);
        tabTools.setVisibility(idx == 2 ? View.VISIBLE : View.GONE);
        tabMe.setVisibility(idx == 3 ? View.VISIBLE : View.GONE);

        styleNavItem(navHome, idx == 0);
        styleNavItem(navFiles, idx == 1);
        styleNavItem(navTools, idx == 2);
        styleNavItem(navMe, idx == 3);

        if (idx == 0) refreshHomeDocs();
        else if (idx == 1) refreshFilesTab();
        else if (idx == 3) refreshMeTab();
    }

    private void styleNavItem(TextView tv, boolean active) {
        int navColor = ContextCompat.getColor(this, active ? R.color.cl_accent : R.color.cl_muted);
        tv.setTextColor(navColor);
        tv.setCompoundDrawableTintList(android.content.res.ColorStateList.valueOf(navColor));
        tv.setSelected(active);
        tv.setTypeface(null, active ? Typeface.BOLD : Typeface.NORMAL);
    }

    // ==================== HOME TAB ====================

    private void setupHomeTab() {
        findViewById(R.id.btn_home_search).setOnClickListener(v -> {
            boolean show = searchBarContainer.getVisibility() != View.VISIBLE;
            searchBarContainer.setVisibility(show ? View.VISIBLE : View.GONE);
            if (!show) {
                etHomeSearch.setText("");
                searchQuery = "";
                refreshHomeDocs();
            }
        });
        findViewById(R.id.btn_home_profile).setOnClickListener(v -> switchTab(3));
        findViewById(R.id.btn_search_clear).setOnClickListener(v -> {
            etHomeSearch.setText("");
            searchQuery = "";
            refreshHomeDocs();
        });
        etHomeSearch.addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) {}
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) {
                searchQuery = s == null ? "" : s.toString().trim().toLowerCase(Locale.ROOT);
                refreshHomeDocs();
            }
            @Override public void afterTextChanged(Editable s) {}
        });

        // 8 Quick Actions
        findViewById(R.id.qa_smart_scan).setOnClickListener(v -> launchCameraWithMode("doc"));
        findViewById(R.id.qa_img_import).setOnClickListener(v -> {
            Intent i = new Intent(this, DocScannerActivity.class);
            i.putExtra(DocScannerActivity.EXTRA_AUTO_GALLERY, true);
            startActivity(i);
        });
        findViewById(R.id.qa_pdf_import).setOnClickListener(v -> {
            Intent i = new Intent(this, DocScannerActivity.class);
            i.putExtra(DocScannerActivity.EXTRA_AUTO_PDF, true);
            startActivity(i);
        });
        findViewById(R.id.qa_id_card).setOnClickListener(v -> startActivity(new Intent(this, IdCardActivity.class)));
        findViewById(R.id.qa_id_photo).setOnClickListener(v -> startActivity(new Intent(this, PassportStudioActivity.class)));
        findViewById(R.id.qa_ocr).setOnClickListener(v -> startActivity(new Intent(this, OcrActivity.class)));
        findViewById(R.id.qa_pdf_tools).setOnClickListener(v -> startActivity(new Intent(this, PdfToolsActivity.class)));
        findViewById(R.id.qa_all_tools).setOnClickListener(v -> switchTab(2));

        btnHomeSort.setOnClickListener(v -> {
            sortMode = (sortMode + 1) % 4;
            String[] labels = new String[]{"↕ নতুন", "↕ পুরনো", "↕ A-Z", "↕ Z-A"};
            btnHomeSort.setText(labels[sortMode]);
            refreshHomeDocs();
        });

        btnHomeViewToggle.setOnClickListener(v -> {
            homeGridMode = !homeGridMode;
            btnHomeViewToggle.setText(homeGridMode ? "☰" : "⊞");
            refreshHomeDocs();
        });

        btnHomeSelect.setOnClickListener(v -> {
            selectMode = !selectMode;
            selectedDocIds.clear();
            selectActionBar.setVisibility(selectMode ? View.VISIBLE : View.GONE);
            refreshHomeDocs();
        });

        findViewById(R.id.btn_sel_cancel).setOnClickListener(v -> exitSelectMode());
        findViewById(R.id.btn_sel_share).setOnClickListener(v -> shareSelectedDocsAsPdf());
        findViewById(R.id.btn_sel_merge).setOnClickListener(v -> mergeSelectedDocs());
        findViewById(R.id.btn_sel_move).setOnClickListener(v -> moveSelectedDocsToFolder());
        findViewById(R.id.btn_sel_delete).setOnClickListener(v -> trashSelectedDocs());
    }

    private void exitSelectMode() {
        selectMode = false;
        selectedDocIds.clear();
        selectActionBar.setVisibility(View.GONE);
        refreshHomeDocs();
    }

    private void shareSelectedDocsAsPdf() {
        if (selectedDocIds.isEmpty()) {
            Toast.makeText(this, "অন্তত একটি ডকুমেন্ট নির্বাচন করুন", Toast.LENGTH_SHORT).show();
            return;
        }
        final List<String> ids = new ArrayList<>(selectedDocIds);
        executor.execute(() -> {
            List<Bitmap> pages = new ArrayList<>();
            for (String id : ids) {
                DocumentStore.DocItem doc = DocumentStore.getById(this, id);
                if (doc != null) pages.addAll(DocumentStore.loadAllPageBitmaps(this, doc, 1400));
            }
            if (pages.isEmpty()) return;
            try {
                String name = "camlab_Shared_" + System.currentTimeMillis() + ".pdf";
                File pdf = NativePdfUtils.saveBitmapsToPdf(this, pages, name, true);
                runOnUiThread(() -> {
                    exitSelectMode();
                    if (pdf != null) NativePdfUtils.shareFile(this, pdf, "application/pdf");
                });
            } catch (Exception ignored) {}
        });
    }

    private void mergeSelectedDocs() {
        if (selectedDocIds.size() < 2) {
            Toast.makeText(this, "মার্জ করতে অন্তত ২টি ডকুমেন্ট নির্বাচন করুন", Toast.LENGTH_SHORT).show();
            return;
        }
        final List<String> ids = new ArrayList<>(selectedDocIds);
        executor.execute(() -> {
            DocumentStore.DocItem merged = DocumentStore.mergeDocs(this, ids, "মার্জড ডকুমেন্ট");
            runOnUiThread(() -> {
                exitSelectMode();
                Toast.makeText(this, merged != null ? "✅ নতুন মার্জড ডকুমেন্ট তৈরি হয়েছে!"
                        : "মার্জড ডকুমেন্ট সেভ হয়নি। আগের স্ক্যানগুলো বদলায়নি।", Toast.LENGTH_SHORT).show();
            });
        });
    }

    private void moveSelectedDocsToFolder() {
        if (selectedDocIds.isEmpty()) return;
        List<String> folders = DocumentStore.getFolders(this);
        List<String> opts = new ArrayList<>();
        opts.add("সকল ডকুমেন্ট (মূল ফোল্ডার)");
        opts.addAll(folders);
        new AlertDialog.Builder(this)
                .setTitle("📁 ফোল্ডারে সরান")
                .setItems(opts.toArray(new String[0]), (d, which) -> {
                    String folder = which == 0 ? "" : folders.get(which - 1);
                    for (String id : selectedDocIds) {
                        DocumentStore.moveDocToFolder(this, id, folder);
                    }
                    exitSelectMode();
                    Toast.makeText(this, "✅ ফোল্ডারে সরানো হয়েছে", Toast.LENGTH_SHORT).show();
                })
                .show();
    }

    private void trashSelectedDocs() {
        if (selectedDocIds.isEmpty()) return;
        for (String id : selectedDocIds) {
            DocumentStore.moveToTrash(this, id);
        }
        exitSelectMode();
        Toast.makeText(this, "🗑️ নির্বাচিত ডকুমেন্ট ট্র্যাশে পাঠানো হয়েছে", Toast.LENGTH_SHORT).show();
    }

    private void refreshHomeDocs() {
        List<DocumentStore.DocItem> all = DocumentStore.getActiveDocs(this);
        List<DocumentStore.DocItem> filtered = new ArrayList<>();
        for (DocumentStore.DocItem d : all) {
            if (searchQuery.isEmpty() || (d.title != null && d.title.toLowerCase(Locale.ROOT).contains(searchQuery))) {
                filtered.add(d);
            }
        }
        sortDocs(filtered);

        homeDocsContainer.removeAllViews();
        if (filtered.isEmpty()) {
            homeEmptyState.setVisibility(View.VISIBLE);
            return;
        }
        homeEmptyState.setVisibility(View.GONE);
        renderDocumentCards(homeDocsContainer, filtered, homeGridMode, false);
    }

    private void sortDocs(List<DocumentStore.DocItem> list) {
        Collections.sort(list, (a, b) -> {
            if (sortMode == 1) return Long.compare(a.updated, b.updated);
            if (sortMode == 2) return a.title.compareToIgnoreCase(b.title);
            if (sortMode == 3) return b.title.compareToIgnoreCase(a.title);
            return Long.compare(b.updated, a.updated);
        });
    }

    private void renderDocumentCards(LinearLayout container, List<DocumentStore.DocItem> items, boolean asGrid, boolean isTrash) {
        container.removeAllViews();
        float density = getResources().getDisplayMetrics().density;
        SimpleDateFormat sdf = new SimpleDateFormat("dd MMM, HH:mm", Locale.getDefault());

        if (asGrid && !isTrash) {
            LinearLayout row = null;
            int gap = Math.round(10 * density);
            for (int i = 0; i < items.size(); i++) {
                if (i % 2 == 0) {
                    row = new LinearLayout(this);
                    row.setOrientation(LinearLayout.HORIZONTAL);
                    LinearLayout.LayoutParams rlp = new LinearLayout.LayoutParams(
                            LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
                    rlp.bottomMargin = gap;
                    row.setLayoutParams(rlp);
                    container.addView(row);
                }
                DocumentStore.DocItem doc = items.get(i);
                View card = buildGridDocCard(doc, sdf, density);
                LinearLayout.LayoutParams clp = new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f);
                if (i % 2 == 0) clp.rightMargin = gap / 2;
                else clp.leftMargin = gap / 2;
                card.setLayoutParams(clp);
                if (row != null) row.addView(card);
            }
            if (items.size() % 2 == 1 && row != null) {
                View spacer = new View(this);
                spacer.setLayoutParams(new LinearLayout.LayoutParams(0, 1, 1f));
                row.addView(spacer);
            }
            return;
        }

        for (DocumentStore.DocItem doc : items) {
            View card = buildListDocCard(doc, sdf, density, isTrash);
            container.addView(card);
        }
    }

    private View buildListDocCard(DocumentStore.DocItem doc, SimpleDateFormat sdf, float density, boolean isTrash) {
        LinearLayout card = new LinearLayout(this);
        card.setOrientation(LinearLayout.HORIZONTAL);
        card.setGravity(Gravity.CENTER_VERTICAL);
        card.setBackgroundResource(R.drawable.bg_card);
        int pad = Math.round(12 * density);
        card.setPadding(pad, pad, Math.round(8 * density), pad);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        lp.bottomMargin = Math.round(10 * density);
        card.setLayoutParams(lp);

        if (selectMode && !isTrash) {
            TextView check = new TextView(this);
            boolean checked = selectedDocIds.contains(doc.id);
            check.setText(checked ? "☑️" : "⬜");
            check.setTextSize(18f);
            check.setPadding(0, 0, Math.round(8 * density), 0);
            card.addView(check);
        }

        ImageView thumb = new ImageView(this);
        LinearLayout.LayoutParams tlp = new LinearLayout.LayoutParams(Math.round(52 * density), Math.round(64 * density));
        tlp.rightMargin = Math.round(12 * density);
        thumb.setLayoutParams(tlp);
        thumb.setScaleType(ImageView.ScaleType.CENTER_CROP);
        thumb.setBackgroundColor(Color.parseColor("#E2E8F0"));
        if (doc.locked) {
            thumb.setImageBitmap(getLockedThumbBitmap());
        } else {
            Bitmap tb = DocumentStore.loadThumbnail(this, doc, 180);
            if (tb != null) thumb.setImageBitmap(tb);
        }
        card.addView(thumb);

        LinearLayout info = new LinearLayout(this);
        info.setOrientation(LinearLayout.VERTICAL);
        info.setLayoutParams(new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f));

        TextView title = new TextView(this);
        title.setText((doc.locked ? "🔒 " : "") + doc.title);
        title.setTextColor(Color.parseColor("#0F172A"));
        title.setTextSize(14f);
        title.setTypeface(null, Typeface.BOLD);
        title.setMaxLines(1);
        title.setEllipsize(TextUtils.TruncateAt.END);
        info.addView(title);

        int pageCount = doc.pages != null ? doc.pages.size() : 0;
        TextView meta = new TextView(this);
        meta.setText(sdf.format(new Date(doc.updated)) + "  •  " + pageCount + " পেজ" + (doc.locked ? "  •  🔒 লক করা" : ""));
        meta.setTextColor(Color.parseColor(doc.locked ? "#B45309" : "#64748B"));
        meta.setTextSize(11.5f);
        meta.setPadding(0, Math.round(3 * density), 0, 0);
        info.addView(meta);

        if ((doc.folder != null && !doc.folder.isEmpty()) || (doc.tags != null && !doc.tags.isEmpty())) {
            StringBuilder chipTxt = new StringBuilder();
            if (doc.folder != null && !doc.folder.isEmpty()) chipTxt.append("📁 ").append(doc.folder);
            if (doc.tags != null && !doc.tags.isEmpty()) {
                if (chipTxt.length() > 0) chipTxt.append("  ");
                chipTxt.append("🏷️ ").append(doc.tags.get(0));
            }
            TextView chip = new TextView(this);
            chip.setText(chipTxt.toString());
            chip.setTextColor(Color.parseColor("#006C58"));
            chip.setTextSize(10.5f);
            chip.setPadding(0, Math.round(3 * density), 0, 0);
            info.addView(chip);
        }

        card.addView(info);

        TextView menuBtn = new TextView(this);
        menuBtn.setText("⋮");
        menuBtn.setTextColor(Color.parseColor("#64748B"));
        menuBtn.setTextSize(20f);
        menuBtn.setTypeface(null, Typeface.BOLD);
        menuBtn.setGravity(Gravity.CENTER);
        menuBtn.setLayoutParams(new LinearLayout.LayoutParams(Math.round(34 * density), Math.round(40 * density)));
        menuBtn.setOnClickListener(v -> showDocPopupMenu(v, doc, isTrash));
        card.addView(menuBtn);

        card.setOnClickListener(v -> {
            if (isTrash) {
                showDocPopupMenu(menuBtn, doc, true);
                return;
            }
            if (selectMode) {
                if (selectedDocIds.contains(doc.id)) selectedDocIds.remove(doc.id);
                else selectedDocIds.add(doc.id);
                refreshHomeDocs();
            } else {
                openDocDetail(doc.id);
            }
        });

        return card;
    }

    private View buildGridDocCard(DocumentStore.DocItem doc, SimpleDateFormat sdf, float density) {
        LinearLayout card = new LinearLayout(this);
        card.setOrientation(LinearLayout.VERTICAL);
        card.setBackgroundResource(R.drawable.bg_card);
        int pad = Math.round(10 * density);
        card.setPadding(pad, pad, pad, pad);

        ImageView thumb = new ImageView(this);
        thumb.setLayoutParams(new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, Math.round(135 * density)));
        thumb.setScaleType(ImageView.ScaleType.CENTER_CROP);
        thumb.setBackgroundColor(Color.parseColor("#E2E8F0"));
        if (doc.locked) {
            thumb.setImageBitmap(getLockedThumbBitmap());
        } else {
            Bitmap tb = DocumentStore.loadThumbnail(this, doc, 260);
            if (tb != null) thumb.setImageBitmap(tb);
        }
        card.addView(thumb);

        LinearLayout bottomRow = new LinearLayout(this);
        bottomRow.setOrientation(LinearLayout.HORIZONTAL);
        bottomRow.setGravity(Gravity.CENTER_VERTICAL);
        bottomRow.setPadding(0, Math.round(6 * density), 0, 0);

        LinearLayout info = new LinearLayout(this);
        info.setOrientation(LinearLayout.VERTICAL);
        info.setLayoutParams(new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f));

        TextView title = new TextView(this);
        title.setText((selectMode ? (selectedDocIds.contains(doc.id) ? "☑️ " : "⬜ ") : "")
                + (doc.locked ? "🔒 " : "") + doc.title);
        title.setTextColor(Color.parseColor("#0F172A"));
        title.setTextSize(13f);
        title.setTypeface(null, Typeface.BOLD);
        title.setMaxLines(1);
        title.setEllipsize(TextUtils.TruncateAt.END);
        info.addView(title);

        int pageCount = doc.pages != null ? doc.pages.size() : 0;
        TextView meta = new TextView(this);
        meta.setText(sdf.format(new Date(doc.updated)) + " • " + pageCount + " পেজ" + (doc.locked ? " • 🔒" : ""));
        meta.setTextColor(Color.parseColor(doc.locked ? "#B45309" : "#64748B"));
        meta.setTextSize(10.5f);
        info.addView(meta);

        bottomRow.addView(info);

        TextView menuBtn = new TextView(this);
        menuBtn.setText("⋮");
        menuBtn.setTextColor(Color.parseColor("#64748B"));
        menuBtn.setTextSize(18f);
        menuBtn.setTypeface(null, Typeface.BOLD);
        menuBtn.setPadding(Math.round(6 * density), 0, Math.round(2 * density), 0);
        menuBtn.setOnClickListener(v -> showDocPopupMenu(v, doc, false));
        bottomRow.addView(menuBtn);

        card.addView(bottomRow);

        card.setOnClickListener(v -> {
            if (selectMode) {
                if (selectedDocIds.contains(doc.id)) selectedDocIds.remove(doc.id);
                else selectedDocIds.add(doc.id);
                refreshHomeDocs();
            } else {
                openDocDetail(doc.id);
            }
        });
        return card;
    }

    private Bitmap getLockedThumbBitmap() {
        if (cachedLockedThumb != null && !cachedLockedThumb.isRecycled()) return cachedLockedThumb;
        Bitmap bmp = Bitmap.createBitmap(180, 220, Bitmap.Config.ARGB_8888);
        Canvas c = new Canvas(bmp);
        c.drawColor(Color.parseColor("#1E293B"));
        Paint p = new Paint(Paint.ANTI_ALIAS_FLAG);
        p.setColor(Color.parseColor("#F59E0B"));
        p.setTextAlign(Paint.Align.CENTER);
        p.setTextSize(54f);
        c.drawText("🔒", 90f, 118f, p);
        p.setColor(Color.parseColor("#94A3B8"));
        p.setTextSize(20f);
        p.setTypeface(Typeface.create(Typeface.DEFAULT, Typeface.BOLD));
        c.drawText("লক করা", 90f, 160f, p);
        cachedLockedThumb = bmp;
        return bmp;
    }

    private void openDocDetail(String docId) {
        DocumentStore.DocItem doc = DocumentStore.getById(this, docId);
        if (doc != null && doc.locked) {
            verifyPinAndRun("🔐 ডকুমেন্ট আনলক করুন", () -> launchDocDetailDirectly(docId));
            return;
        }
        launchDocDetailDirectly(docId);
    }

    private void launchDocDetailDirectly(String docId) {
        Intent i = new Intent(this, DocScannerActivity.class);
        i.putExtra(DocScannerActivity.EXTRA_DOC_ID, docId);
        startActivity(i);
    }

    private void verifyPinAndRun(String title, Runnable onSuccess) {
        String masterPin = DocumentStore.getMasterPin(this);
        if (masterPin.isEmpty()) {
            onSuccess.run();
            return;
        }
        EditText input = new EditText(this);
        input.setHint("৪–৬ ডিজিটের পিন দিন");
        input.setInputType(InputType.TYPE_CLASS_NUMBER | InputType.TYPE_NUMBER_VARIATION_PASSWORD);
        new AlertDialog.Builder(this)
                .setTitle(title)
                .setView(input)
                .setPositiveButton("যাচাই করুন", (d, w) -> {
                    String entered = input.getText().toString().trim();
                    if (masterPin.equals(entered)) {
                        onSuccess.run();
                    } else {
                        Toast.makeText(this, "❌ ভুল পিন! আবার চেষ্টা করুন", Toast.LENGTH_SHORT).show();
                    }
                })
                .setNegativeButton("বাতিল", null)
                .show();
    }

    private void toggleDocPinLock(DocumentStore.DocItem doc) {
        String masterPin = DocumentStore.getMasterPin(this);
        if (doc.locked) {
            verifyPinAndRun("🔓 পিন আনলক করুন", () -> {
                DocumentStore.setDocLocked(this, doc.id, false);
                refreshHomeDocs();
                refreshFilesTab();
                Toast.makeText(this, "🔓 ডকুমেন্ট আনলক করা হয়েছে!", Toast.LENGTH_SHORT).show();
            });
        } else if (masterPin.isEmpty()) {
            EditText input = new EditText(this);
            input.setHint("৪–৬ ডিজিটের নতুন মাস্টার পিন লিখুন");
            input.setInputType(InputType.TYPE_CLASS_NUMBER | InputType.TYPE_NUMBER_VARIATION_PASSWORD);
            new AlertDialog.Builder(this)
                    .setTitle("🔐 মাস্টার পিন সেট ও লক করুন")
                    .setMessage("প্রথমবার লক করার জন্য একটি ৪–৬ ডিজিটের পিন দিন:")
                    .setView(input)
                    .setPositiveButton("সেট ও লক", (d, w) -> {
                        String pin = input.getText().toString().trim();
                        if (pin.length() < 4 || pin.length() > 6) {
                            Toast.makeText(this, "পিন ৪ থেকে ৬ ডিজিটের হতে হবে!", Toast.LENGTH_SHORT).show();
                            return;
                        }
                        DocumentStore.setMasterPin(this, pin);
                        DocumentStore.setDocLocked(this, doc.id, true);
                        refreshHomeDocs();
                        refreshFilesTab();
                        refreshMeTab();
                        Toast.makeText(this, "🔒 পিন সেট ও ডকুমেন্ট লক করা হয়েছে!", Toast.LENGTH_SHORT).show();
                    })
                    .setNegativeButton("বাতিল", null)
                    .show();
        } else {
            DocumentStore.setDocLocked(this, doc.id, true);
            refreshHomeDocs();
            refreshFilesTab();
            Toast.makeText(this, "🔒 ডকুমেন্ট পিন লক করা হয়েছে!", Toast.LENGTH_SHORT).show();
        }
    }

    private void showDocPopupMenu(View anchor, DocumentStore.DocItem doc, boolean isTrash) {
        PopupMenu pm = new PopupMenu(this, anchor);
        if (isTrash) {
            pm.getMenu().add(0, 10, 0, "♻️ রিস্টোর করুন");
            pm.getMenu().add(0, 11, 1, "🗑️ স্থায়ীভাবে মুছুন");
        } else {
            pm.getMenu().add(0, 1, 0, "📤 শেয়ার (PDF)");
            pm.getMenu().add(0, 7, 1, "📖 রিডারে পড়ুন");
            pm.getMenu().add(0, 2, 2, "✏️ রিনেম করুন");
            pm.getMenu().add(0, 3, 3, "📁 ফোল্ডারে সরান");
            pm.getMenu().add(0, 4, 4, "📄 PDF এক্সপোর্ট");
            pm.getMenu().add(0, 6, 5, doc.locked ? "🔓 পিন আনলক করুন" : "🔒 পিন লক করুন");
            pm.getMenu().add(0, 5, 6, "🗑️ ট্র্যাশে পাঠান");
        }
        pm.setOnMenuItemClickListener(item -> {
            int id = item.getItemId();
            if (id == 7) {
                Runnable openReader = () -> {
                    Intent ri = new Intent(this, DocumentReaderActivity.class);
                    ri.putExtra(DocumentReaderActivity.EXTRA_DOC_ID, doc.id);
                    startActivity(ri);
                };
                if (doc.locked) verifyPinAndRun("🔐 পিন দিয়ে রিডারে পড়ুন", openReader);
                else openReader.run();
            } else if (id == 1 || id == 4) {
                final boolean share = (id == 1);
                if (doc.locked) {
                    verifyPinAndRun("🔐 পিন দিয়ে এক্সপোর্ট করুন", () -> exportDocAsPdf(doc, share));
                } else {
                    exportDocAsPdf(doc, share);
                }
            } else if (id == 6) {
                toggleDocPinLock(doc);
            } else if (id == 2) {
                EditText input = new EditText(this);
                input.setText(doc.title);
                new AlertDialog.Builder(this)
                        .setTitle("✏️ রিনেম করুন")
                        .setView(input)
                        .setPositiveButton("সংরক্ষণ", (d, w) -> {
                            String name = input.getText().toString().trim();
                            if (!name.isEmpty()) {
                                DocumentStore.renameDoc(this, doc.id, name);
                                refreshHomeDocs();
                                refreshFilesTab();
                            }
                        })
                        .setNegativeButton("বাতিল", null)
                        .show();
            } else if (id == 3) {
                List<String> folders = DocumentStore.getFolders(this);
                List<String> opts = new ArrayList<>();
                opts.add("সকল ডকুমেন্ট (মূল ফোল্ডার)");
                opts.addAll(folders);
                new AlertDialog.Builder(this)
                        .setTitle("📁 ফোল্ডার বেছে নিন")
                        .setItems(opts.toArray(new String[0]), (d, which) -> {
                            String folder = which == 0 ? "" : folders.get(which - 1);
                            DocumentStore.moveDocToFolder(this, doc.id, folder);
                            refreshHomeDocs();
                            refreshFilesTab();
                            Toast.makeText(this, "✅ ফোল্ডার পরিবর্তন হয়েছে", Toast.LENGTH_SHORT).show();
                        })
                        .show();
            } else if (id == 5) {
                DocumentStore.moveToTrash(this, doc.id);
                refreshHomeDocs();
                refreshFilesTab();
                Toast.makeText(this, "🗑️ ট্র্যাশে পাঠানো হয়েছে", Toast.LENGTH_SHORT).show();
            } else if (id == 10) {
                DocumentStore.restoreFromTrash(this, doc.id);
                refreshHomeDocs();
                refreshFilesTab();
                Toast.makeText(this, "♻️ ডকুমেন্ট রিস্টোর হয়েছে!", Toast.LENGTH_SHORT).show();
            } else if (id == 11) {
                boolean removed = DocumentStore.deletePermanently(this, doc.id);
                refreshFilesTab();
                refreshMeTab();
                Toast.makeText(this, removed ? "✅ স্থায়ীভাবে মুছে ফেলা হয়েছে" : "মুছে ফেলা পুরোপুরি যাচাই করা যায়নি", Toast.LENGTH_SHORT).show();
            }
            return true;
        });
        pm.show();
    }

    private void exportDocAsPdf(DocumentStore.DocItem doc, boolean shareAfter) {
        executor.execute(() -> {
            List<Bitmap> pages = DocumentStore.loadAllPageBitmaps(this, doc, 1600);
            if (pages.isEmpty()) return;
            try {
                String safe = doc.title.replaceAll("[^a-zA-Z0-9_\\-]", "_");
                String fname = (safe.isEmpty() ? "camlab_Doc" : safe) + "_" + System.currentTimeMillis() + ".pdf";
                File saved = NativePdfUtils.saveBitmapsToPdf(this, pages, fname, true);
                runOnUiThread(() -> {
                    Toast.makeText(this, "✅ PDF সংরক্ষিত: Downloads/camlab/" + fname, Toast.LENGTH_LONG).show();
                    if (shareAfter && saved != null) NativePdfUtils.shareFile(this, saved, "application/pdf");
                });
            } catch (Exception e) {
                runOnUiThread(() -> Toast.makeText(this, "ত্রুটি: " + e.getMessage(), Toast.LENGTH_SHORT).show());
            }
        });
    }

    // ==================== FILES TAB ====================

    private void setupFilesTab() {
        findViewById(R.id.btn_new_folder).setOnClickListener(v -> {
            EditText input = new EditText(this);
            input.setHint("ফোল্ডারের নাম লিখুন...");
            new AlertDialog.Builder(this)
                    .setTitle("➕ নতুন ফোল্ডার তৈরি")
                    .setView(input)
                    .setPositiveButton("তৈরি করুন", (d, w) -> {
                        String name = input.getText().toString().trim();
                        if (DocumentStore.addFolder(this, name)) {
                            refreshFilesTab();
                            Toast.makeText(this, "✅ ফোল্ডার তৈরি হয়েছে: " + name, Toast.LENGTH_SHORT).show();
                        }
                    })
                    .setNegativeButton("বাতিল", null)
                    .show();
        });

        btnEmptyTrash.setOnClickListener(v -> new AlertDialog.Builder(this)
                .setTitle("🗑️ ট্র্যাশ খালি করবেন?")
                .setMessage("ট্র্যাশের সকল ডকুমেন্ট স্থায়ীভাবে মুছে যাবে।")
                .setPositiveButton("খালি করুন", (d, w) -> {
                    boolean emptied = DocumentStore.emptyTrash(this);
                    refreshFilesTab();
                    refreshMeTab();
                    Toast.makeText(this, emptied ? "✅ ট্র্যাশ খালি করা হয়েছে" : "ট্র্যাশ খালি করা পুরোপুরি যাচাই করা যায়নি", Toast.LENGTH_SHORT).show();
                })
                .setNegativeButton("বাতিল", null)
                .show());
    }

    private void refreshFilesTab() {
        filesFoldersContainer.removeAllViews();
        float density = getResources().getDisplayMetrics().density;
        List<DocumentStore.DocItem> activeDocs = DocumentStore.getActiveDocs(this);
        List<DocumentStore.DocItem> trashedDocs = DocumentStore.getTrashedDocs(this);
        List<String> folders = DocumentStore.getFolders(this);

        // Folders rows
        addFolderRow("📂 সকল ডকুমেন্ট", activeDocs.size(), "all".equals(filesFilterType), () -> {
            filesFilterType = "all";
            filesFilterValue = "";
            refreshFilesTab();
        }, null);

        for (String folderName : folders) {
            int count = 0;
            for (DocumentStore.DocItem d : activeDocs) {
                if (folderName.equals(d.folder)) count++;
            }
            boolean selected = "folder".equals(filesFilterType) && folderName.equals(filesFilterValue);
            addFolderRow("📁 " + folderName, count, selected, () -> {
                filesFilterType = "folder";
                filesFilterValue = folderName;
                refreshFilesTab();
            }, () -> new AlertDialog.Builder(this)
                    .setTitle("ফোল্ডার মুছবেন?")
                    .setMessage("\"" + folderName + "\" ফোল্ডারটি মুছতে চান? (ডকুমেন্টগুলো মূল ফোল্ডারে থাকবে)")
                    .setPositiveButton("মুছুন", (d, w) -> {
                        DocumentStore.deleteFolder(this, folderName);
                        if (folderName.equals(filesFilterValue)) {
                            filesFilterType = "all";
                            filesFilterValue = "";
                        }
                        refreshFilesTab();
                    })
                    .setNegativeButton("বাতিল", null)
                    .show());
        }

        // Tags horizontal row
        TextView tagHdr = new TextView(this);
        tagHdr.setText("🏷️ ট্যাগসমূহ");
        tagHdr.setTextColor(Color.parseColor("#64748B"));
        tagHdr.setTextSize(12f);
        tagHdr.setTypeface(null, Typeface.BOLD);
        tagHdr.setPadding(Math.round(4 * density), Math.round(8 * density), 0, Math.round(6 * density));
        filesFoldersContainer.addView(tagHdr);

        android.widget.HorizontalScrollView tagScroll = new android.widget.HorizontalScrollView(this);
        tagScroll.setHorizontalScrollBarEnabled(false);
        LinearLayout tagRow = new LinearLayout(this);
        tagRow.setOrientation(LinearLayout.HORIZONTAL);
        for (String tag : DocumentStore.DEFAULT_TAGS) {
            boolean sel = "tag".equals(filesFilterType) && tag.equals(filesFilterValue);
            TextView chip = new TextView(this);
            chip.setText("🏷️ " + tag);
            chip.setTextSize(12f);
            chip.setTextColor(Color.parseColor(sel ? "#FFFFFF" : "#006C58"));
            chip.setBackgroundResource(sel ? R.drawable.bg_pill_teal : R.drawable.bg_chip);
            chip.setPadding(Math.round(12 * density), Math.round(6 * density), Math.round(12 * density), Math.round(6 * density));
            LinearLayout.LayoutParams clp = new LinearLayout.LayoutParams(
                    LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT);
            clp.rightMargin = Math.round(8 * density);
            chip.setLayoutParams(clp);
            chip.setOnClickListener(v -> {
                filesFilterType = "tag";
                filesFilterValue = tag;
                refreshFilesTab();
            });
            tagRow.addView(chip);
        }
        tagScroll.addView(tagRow);
        LinearLayout.LayoutParams tslp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        tslp.bottomMargin = Math.round(10 * density);
        tagScroll.setLayoutParams(tslp);
        filesFoldersContainer.addView(tagScroll);

        // Trash row
        addFolderRow("🗑️ ট্র্যাশ", trashedDocs.size(), "trash".equals(filesFilterType), () -> {
            filesFilterType = "trash";
            filesFilterValue = "";
            refreshFilesTab();
        }, null);

        // Render documents for current files filter
        boolean isTrash = "trash".equals(filesFilterType);
        btnEmptyTrash.setVisibility(isTrash && !trashedDocs.isEmpty() ? View.VISIBLE : View.GONE);

        List<DocumentStore.DocItem> shown = new ArrayList<>();
        if (isTrash) {
            tvFilesActiveTitle.setText("🗑️ ট্র্যাশ (" + trashedDocs.size() + ")");
            shown.addAll(trashedDocs);
        } else if ("folder".equals(filesFilterType)) {
            tvFilesActiveTitle.setText("📁 " + filesFilterValue);
            for (DocumentStore.DocItem d : activeDocs) {
                if (filesFilterValue.equals(d.folder)) shown.add(d);
            }
        } else if ("tag".equals(filesFilterType)) {
            tvFilesActiveTitle.setText("🏷️ " + filesFilterValue);
            for (DocumentStore.DocItem d : activeDocs) {
                if (d.tags != null && d.tags.contains(filesFilterValue)) shown.add(d);
            }
        } else {
            tvFilesActiveTitle.setText("📂 সকল ডকুমেন্ট (" + activeDocs.size() + ")");
            shown.addAll(activeDocs);
        }

        if (shown.isEmpty()) {
            filesDocsContainer.removeAllViews();
            TextView empty = new TextView(this);
            empty.setText(isTrash ? "ট্র্যাশ খালি আছে।" : "এই ফোল্ডারে কোনো ডকুমেন্ট নেই।");
            empty.setTextColor(Color.parseColor("#64748B"));
            empty.setTextSize(13f);
            empty.setGravity(Gravity.CENTER);
            empty.setBackgroundResource(R.drawable.bg_card);
            empty.setPadding(Math.round(16 * density), Math.round(24 * density), Math.round(16 * density), Math.round(24 * density));
            filesDocsContainer.addView(empty);
        } else {
            renderDocumentCards(filesDocsContainer, shown, false, isTrash);
        }
    }

    private void addFolderRow(String label, int count, boolean selected, Runnable onClick, Runnable onLongClick) {
        float density = getResources().getDisplayMetrics().density;
        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setGravity(Gravity.CENTER_VERTICAL);
        row.setBackgroundResource(selected ? R.drawable.bg_chip : R.drawable.bg_card);
        row.setPadding(Math.round(14 * density), Math.round(11 * density), Math.round(14 * density), Math.round(11 * density));
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        lp.bottomMargin = Math.round(8 * density);
        row.setLayoutParams(lp);

        TextView tv = new TextView(this);
        tv.setText(label);
        tv.setTextColor(Color.parseColor(selected ? "#006C58" : "#0F172A"));
        tv.setTextSize(13.5f);
        tv.setTypeface(null, selected ? Typeface.BOLD : Typeface.NORMAL);
        tv.setLayoutParams(new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f));
        row.addView(tv);

        TextView badge = new TextView(this);
        badge.setText(String.valueOf(count));
        badge.setTextColor(Color.parseColor("#64748B"));
        badge.setTextSize(12f);
        badge.setTypeface(null, Typeface.BOLD);
        row.addView(badge);

        row.setOnClickListener(v -> onClick.run());
        if (onLongClick != null) {
            row.setOnLongClickListener(v -> {
                onLongClick.run();
                return true;
            });
        }
        filesFoldersContainer.addView(row);
    }

    // ==================== TOOLS TAB ====================

    private static final class ToolSpec {
        final String emoji;
        final String label;
        final Runnable action;
        ToolSpec(String emoji, String label, Runnable action) {
            this.emoji = emoji;
            this.label = label;
            this.action = action;
        }
    }

    private void setupToolsTab() {
        toolsGroupsContainer.removeAllViews();

        List<ToolSpec> scanTools = new ArrayList<>();
        scanTools.add(new ToolSpec("📷", "স্মার্ট স্ক্যান", () -> launchCameraWithMode("doc")));
        scanTools.add(new ToolSpec("💳", "আইডি কার্ড", () -> startActivity(new Intent(this, IdCardActivity.class))));
        scanTools.add(new ToolSpec("🪪", "আইডি ফটো", () -> startActivity(new Intent(this, PassportStudioActivity.class))));
        scanTools.add(new ToolSpec("📖", "বই স্ক্যান", () -> launchCameraWithMode("book")));
        scanTools.add(new ToolSpec("🖼️", "হোয়াইটবোর্ড", () -> launchCameraWithMode("whiteboard")));
        scanTools.add(new ToolSpec("📱", "QR কোড", () -> launchCameraWithMode("qr")));
        addToolGroup("📷 স্ক্যান", scanTools);

        List<ToolSpec> importTools = new ArrayList<>();
        importTools.add(new ToolSpec("🖼️", "ছবি ইমপোর্ট", () -> {
            Intent i = new Intent(this, DocScannerActivity.class);
            i.putExtra(DocScannerActivity.EXTRA_AUTO_GALLERY, true);
            startActivity(i);
        }));
        importTools.add(new ToolSpec("📄", "PDF ইমপোর্ট", () -> {
            Intent i = new Intent(this, DocScannerActivity.class);
            i.putExtra(DocScannerActivity.EXTRA_AUTO_PDF, true);
            startActivity(i);
        }));
        addToolGroup("📥 ইমপোর্ট", importTools);

        List<ToolSpec> convertTools = new ArrayList<>();
        convertTools.add(new ToolSpec("📝", "PDF → Word", () -> startActivity(new Intent(this, OcrActivity.class))));
        convertTools.add(new ToolSpec("📊", "ছবি → Excel", () -> launchCameraWithMode("excel")));
        convertTools.add(new ToolSpec("📽️", "PDF → PPT", () -> startActivity(new Intent(this, PdfToolsActivity.class))));
        convertTools.add(new ToolSpec("🖼️", "PDF → JPG", () -> startActivity(new Intent(this, PdfToolsActivity.class))));
        convertTools.add(new ToolSpec("📜", "লং ইমেজ", () -> startActivity(new Intent(this, DocScannerActivity.class))));
        convertTools.add(new ToolSpec("🌐", "টেক্সট → PDF", this::showTextToPdfDialog));
        addToolGroup("🔄 কনভার্ট", convertTools);

        List<ToolSpec> aiEditTools = new ArrayList<>();
        aiEditTools.add(new ToolSpec("📖", "ডকুমেন্ট রিডার", () -> startActivity(new Intent(this, DocumentReaderActivity.class))));
        aiEditTools.add(new ToolSpec("🌟", "AI সুপার ফিল্টার", () -> launchDocAutoAction("ai_super", "🌟 AI সুপার ফিল্টার")));
        aiEditTools.add(new ToolSpec("📐", "কার্ভ ফ্ল্যাটেন", () -> launchDocAutoAction("dewarp", "📐 কার্ভ ফ্ল্যাটেন")));
        aiEditTools.add(new ToolSpec("📝", "হাতের লেখা মোছা", () -> launchDocAutoAction("erase_hw", "📝 হাতের লেখা মোছা")));
        aiEditTools.add(new ToolSpec("🧼", "ওয়াটারমার্ক রিমুভ", () -> launchDocAutoAction("remove_watermark", "🧼 ওয়াটারমার্ক রিমুভ")));
        aiEditTools.add(new ToolSpec("🖼️", "ছবি রিস্টোর", () -> launchDocAutoAction("restore_photo", "🖼️ ছবি রিস্টোর")));
        aiEditTools.add(new ToolSpec("📺", "মোয়ারে রিমুভ", () -> launchDocAutoAction("moire", "📺 মোয়ারে রিমুভ")));
        aiEditTools.add(new ToolSpec("✨", "HD রিস্টোর", () -> launchDocAutoAction("hd_restore", "✨ HD রিস্টোর")));
        aiEditTools.add(new ToolSpec("🎨", "ডুডল ও মোজাইক", () -> startActivity(new Intent(this, WatermarkActivity.class))));
        aiEditTools.add(new ToolSpec("🧾", "রসিদ ও খরচ", () -> startActivity(new Intent(this, ReceiptTrackerActivity.class))));
        aiEditTools.add(new ToolSpec("🔢", "কাউন্ট", () -> startActivity(new Intent(this, CountObjectsActivity.class))));
        addToolGroup("✨ এডিটিং ও AI", aiEditTools);

        List<ToolSpec> pdfEditTools = new ArrayList<>();
        pdfEditTools.add(new ToolSpec("🔗", "PDF মার্জ", () -> startActivity(new Intent(this, PdfToolsActivity.class))));
        pdfEditTools.add(new ToolSpec("✂️", "PDF স্প্লিট", () -> startActivity(new Intent(this, PdfToolsActivity.class))));
        pdfEditTools.add(new ToolSpec("🗜️", "কম্প্রেস", () -> startActivity(new Intent(this, PdfToolsActivity.class))));
        pdfEditTools.add(new ToolSpec("✍️", "সিগনেচার", () -> startActivity(new Intent(this, WatermarkActivity.class))));
        pdfEditTools.add(new ToolSpec("💧", "ওয়াটারমার্ক", () -> startActivity(new Intent(this, WatermarkActivity.class))));
        pdfEditTools.add(new ToolSpec("🧩", "কোলাজ", () -> startActivity(new Intent(this, PdfToolsActivity.class))));
        addToolGroup("📑 PDF এডিট", pdfEditTools);

        List<ToolSpec> otherTools = new ArrayList<>();
        otherTools.add(new ToolSpec("🔤", "টেক্সট (OCR)", () -> startActivity(new Intent(this, OcrActivity.class))));
        otherTools.add(new ToolSpec("🏁", "QR হিস্ট্রি", () -> startActivity(new Intent(this, OcrActivity.class))));
        otherTools.add(new ToolSpec("🗑️", "ট্র্যাশ", () -> {
            filesFilterType = "trash";
            filesFilterValue = "";
            switchTab(1);
        }));
        addToolGroup("🧰 অন্যান্য", otherTools);
    }

    private void launchDocAutoAction(String actionKey, String title) {
        String[] opts = new String[]{"📷 ক্যামেরা দিয়ে স্ক্যান", "🖼️ গ্যালারি থেকে ছবি নির্বাচন"};
        new AlertDialog.Builder(this)
                .setTitle(title)
                .setItems(opts, (d, which) -> {
                    Intent i = new Intent(this, DocScannerActivity.class);
                    i.putExtra(DocScannerActivity.EXTRA_AUTO_ACTION, actionKey);
                    if (which == 0) {
                        i.putExtra(DocScannerActivity.EXTRA_AUTO_CAMERA, true);
                    } else {
                        i.putExtra(DocScannerActivity.EXTRA_AUTO_GALLERY, true);
                    }
                    startActivity(i);
                })
                .show();
    }

    private void showTextToPdfDialog() {
        float d = getResources().getDisplayMetrics().density;
        int pad = Math.round(16 * d);
        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setPadding(pad, pad / 2, pad, pad / 2);

        EditText etTitle = new EditText(this);
        etTitle.setHint("ডকুমেন্টের শিরোনাম (যেমন: নোটিশ / নোট)");
        etTitle.setSingleLine(true);
        box.addView(etTitle);

        EditText etBody = new EditText(this);
        etBody.setHint("বাংলা/ইংরেজি টেক্সট বা HTML কোড এখানে লিখুন বা পেস্ট করুন...");
        etBody.setMinLines(6);
        etBody.setMaxLines(12);
        etBody.setGravity(Gravity.TOP | Gravity.START);
        etBody.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_MULTI_LINE);
        box.addView(etBody);

        new AlertDialog.Builder(this)
                .setTitle("🌐 টেক্সট / HTML → PDF")
                .setView(box)
                .setPositiveButton("📄 PDF তৈরি করুন", (dialog, which) -> {
                    final String title = etTitle.getText().toString().trim();
                    final String body = etBody.getText().toString().trim();
                    if (body.isEmpty()) {
                        Toast.makeText(this, "অনুগ্রহ করে কিছু টেক্সট লিখুন!", Toast.LENGTH_SHORT).show();
                        return;
                    }
                    Toast.makeText(this, "📄 A4 PDF তৈরি হচ্ছে...", Toast.LENGTH_SHORT).show();
                    executor.execute(() -> {
                        try {
                            String fname = DocumentStore.getDocNamePrefix(this) + "Text_" + System.currentTimeMillis() + ".pdf";
                            File pdf = NativePdfUtils.exportTextToPdf(this, title, body, fname);
                            runOnUiThread(() -> {
                                Toast.makeText(this, "✅ PDF সংরক্ষিত: Downloads/camlab/" + fname, Toast.LENGTH_LONG).show();
                                if (pdf != null) NativePdfUtils.shareFile(this, pdf, "application/pdf");
                            });
                        } catch (Exception e) {
                            runOnUiThread(() -> Toast.makeText(this, "PDF তৈরি ব্যর্থ: " + e.getMessage(), Toast.LENGTH_SHORT).show());
                        }
                    });
                })
                .setNegativeButton("বাতিল", null)
                .show();
    }

    private void addToolGroup(String title, List<ToolSpec> tools) {
        float density = getResources().getDisplayMetrics().density;

        LinearLayout card = new LinearLayout(this);
        card.setOrientation(LinearLayout.VERTICAL);
        card.setBackgroundResource(R.drawable.bg_card);
        card.setPadding(Math.round(12 * density), Math.round(12 * density), Math.round(12 * density), Math.round(8 * density));
        LinearLayout.LayoutParams clp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        clp.bottomMargin = Math.round(12 * density);
        card.setLayoutParams(clp);

        TextView hdr = new TextView(this);
        hdr.setText(title);
        hdr.setTextColor(Color.parseColor("#0F172A"));
        hdr.setTextSize(14f);
        hdr.setTypeface(null, Typeface.BOLD);
        hdr.setPadding(Math.round(4 * density), 0, 0, Math.round(10 * density));
        card.addView(hdr);

        int cols = 3;
        LinearLayout row = null;
        for (int i = 0; i < tools.size(); i++) {
            if (i % cols == 0) {
                row = new LinearLayout(this);
                row.setOrientation(LinearLayout.HORIZONTAL);
                LinearLayout.LayoutParams rlp = new LinearLayout.LayoutParams(
                        LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
                rlp.bottomMargin = Math.round(10 * density);
                row.setLayoutParams(rlp);
                card.addView(row);
            }
            ToolSpec t = tools.get(i);
            LinearLayout tile = new LinearLayout(this);
            tile.setOrientation(LinearLayout.VERTICAL);
            tile.setGravity(Gravity.CENTER);
            tile.setLayoutParams(new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f));
            tile.setPadding(Math.round(4 * density), Math.round(6 * density), Math.round(4 * density), Math.round(6 * density));

            TextView icon = new TextView(this);
            icon.setText(t.emoji);
            icon.setTextSize(20f);
            icon.setGravity(Gravity.CENTER);
            icon.setBackgroundResource(R.drawable.bg_icon_circle);
            icon.setLayoutParams(new LinearLayout.LayoutParams(Math.round(46 * density), Math.round(46 * density)));
            tile.addView(icon);

            TextView lbl = new TextView(this);
            lbl.setText(t.label);
            lbl.setTextColor(Color.parseColor("#0F172A"));
            lbl.setTextSize(11.5f);
            lbl.setGravity(Gravity.CENTER);
            lbl.setPadding(0, Math.round(5 * density), 0, 0);
            tile.addView(lbl);

            tile.setOnClickListener(v -> t.action.run());
            if (row != null) row.addView(tile);
        }

        int rem = tools.size() % cols;
        if (rem != 0 && row != null) {
            for (int k = rem; k < cols; k++) {
                View spacer = new View(this);
                spacer.setLayoutParams(new LinearLayout.LayoutParams(0, 1, 1f));
                row.addView(spacer);
            }
        }

        toolsGroupsContainer.addView(card);
    }

    // ==================== ME TAB ====================

    private void setupMeTab() {
        SharedPreferences prefs = getSharedPreferences(PREFS_NAME, MODE_PRIVATE);

        findViewById(R.id.btn_me_edit_name).setOnClickListener(v -> {
            EditText input = new EditText(this);
            input.setText(prefs.getString("profile_name", "camlab ব্যবহারকারী"));
            new AlertDialog.Builder(this)
                    .setTitle("✏️ প্রোফাইল নাম পরিবর্তন")
                    .setView(input)
                    .setPositiveButton("সংরক্ষণ", (d, w) -> {
                        String name = input.getText().toString().trim();
                        if (!name.isEmpty()) {
                            prefs.edit().putString("profile_name", name).apply();
                            refreshMeTab();
                        }
                    })
                    .setNegativeButton("বাতিল", null)
                    .show();
        });

        findViewById(R.id.row_pref_filter).setOnClickListener(v -> new AlertDialog.Builder(this)
                .setTitle("ডিফল্ট ফিল্টার নির্বাচন করুন")
                .setItems(FILTER_NAMES, (d, which) -> {
                    prefs.edit().putInt("default_filter", which).apply();
                    refreshMeTab();
                })
                .show());

        switchAutoCrop.setOnCheckedChangeListener((btn, isChecked) ->
                prefs.edit().putBoolean("auto_crop", isChecked).apply());

        switchAutoCapture.setOnCheckedChangeListener((btn, isChecked) ->
                prefs.edit().putBoolean(InAppCameraActivity.PREF_AUTO_CAPTURE, isChecked).apply());

        findViewById(R.id.row_pref_pdf_size).setOnClickListener(v -> {
            String[] sizes = new String[]{"A4", "Letter", "Auto"};
            new AlertDialog.Builder(this)
                    .setTitle("PDF পেজ সাইজ")
                    .setItems(sizes, (d, which) -> {
                        prefs.edit().putString("pdf_size", sizes[which]).apply();
                        refreshMeTab();
                    })
                    .show();
        });

        findViewById(R.id.row_pref_pdf_quality).setOnClickListener(v -> {
            String[] quals = new String[]{"উচ্চ", "মাঝারি", "কম"};
            new AlertDialog.Builder(this)
                    .setTitle("PDF কোয়ালিটি")
                    .setItems(quals, (d, which) -> {
                        prefs.edit().putString("pdf_quality", quals[which]).apply();
                        refreshMeTab();
                    })
                    .show();
        });

        findViewById(R.id.row_pref_doc_prefix).setOnClickListener(v -> {
            EditText input = new EditText(this);
            input.setText(DocumentStore.getDocNamePrefix(this));
            input.setHint("যেমন: camlab_");
            new AlertDialog.Builder(this)
                    .setTitle("🏷️ ডকুমেন্ট নাম প্রিফিক্স")
                    .setMessage("নতুন স্ক্যান করা ডকুমেন্টের নামের শুরুতে এই প্রিফিক্স যুক্ত হবে:")
                    .setView(input)
                    .setPositiveButton("সংরক্ষণ", (d, w) -> {
                        DocumentStore.setDocNamePrefix(this, input.getText().toString().trim());
                        refreshMeTab();
                        Toast.makeText(this, "✅ নাম প্রিফিক্স আপডেট হয়েছে!", Toast.LENGTH_SHORT).show();
                    })
                    .setNegativeButton("বাতিল", null)
                    .show();
        });

        findViewById(R.id.row_pref_master_pin).setOnClickListener(v -> promptMasterPinSettings());

        findViewById(R.id.btn_me_clean_cache).setOnClickListener(v -> new AlertDialog.Builder(this)
                .setTitle("🧹 ক্যাশ পরিষ্কার করবেন?")
                .setMessage("শুধুমাত্র অস্থায়ী ক্যাশ ফাইল মুছে ফেলা হবে। আপনার সংরক্ষিত ডকুমেন্ট ও PDF সম্পূর্ণ নিরাপদ থাকবে।")
                .setPositiveButton("পরিষ্কার করুন", (d, w) -> executor.execute(() -> {
                    long freed = DocumentStore.cleanAppCache(this);
                    String freedLabel = formatBytes(freed);
                    runOnUiThread(() -> {
                        refreshMeTab();
                        Toast.makeText(this, "✅ ক্যাশ পরিষ্কার সম্পন্ন! " + freedLabel + " মুক্ত হয়েছে", Toast.LENGTH_LONG).show();
                    });
                }))
                .setNegativeButton("বাতিল", null)
                .show());

        findViewById(R.id.btn_me_backup_export).setOnClickListener(v -> new AlertDialog.Builder(this)
                .setTitle("লাইব্রেরির ব্যাকআপ")
                .setMessage("এই ফাইল এনক্রিপ্ট করা নয়। লক করা বা ট্র্যাশে রাখা পেজও এতে থাকবে। কেবল নিজের নিরাপদ জায়গায় রাখুন।")
                .setNegativeButton("বাতিল", null)
                .setPositiveButton("ব্যাকআপ তৈরি করুন", (dialog, which) -> executor.execute(() -> {
                    try {
                        File f = DocumentStore.exportBackupJson(this);
                        runOnUiThread(() -> {
                            String message = f.length() > LegacyBackupRestore.MAX_ARCHIVE
                                    ? "ব্যাকআপ তৈরি হয়েছে। ফাইলটি এই সংস্করণের ১২ MiB রিস্টোর সীমার চেয়ে বড়।"
                                    : "✅ ব্যাকআপ তৈরি হয়েছে: " + f.getName();
                            Toast.makeText(this, message, Toast.LENGTH_LONG).show();
                            NativePdfUtils.shareFile(this, f, "application/json");
                        });
                    } catch (Exception e) {
                        runOnUiThread(() -> Toast.makeText(this, "ব্যাকআপ ব্যর্থ: " + e.getMessage(), Toast.LENGTH_SHORT).show());
                    }
                }))
                .show());

        findViewById(R.id.btn_me_backup_restore).setOnClickListener(v -> new AlertDialog.Builder(this)
                .setTitle("পুরোনো Cam Lab ব্যাকআপ রিস্টোর")
                .setMessage("সর্বোচ্চ ১২ MiB-এর .camlab.json ফাইল বেছে নিন। আগের ডকুমেন্টের জায়গায় কিছু লেখা হবে না। লক করা ডকুমেন্ট থাকলে আগে মাস্টার পিন সেট করুন।")
                .setNegativeButton("বাতিল", null)
                .setPositiveButton("ফাইল বেছে নিন", (dialog, which) -> backupRestoreLauncher.launch("*/*"))
                .show());
    }

    private void promptMasterPinSettings() {
        String existingPin = DocumentStore.getMasterPin(this);
        if (existingPin.isEmpty()) {
            showNewPinInputDialog();
        } else {
            verifyPinAndRun("🔐 বর্তমান পিন যাচাই করুন", () -> {
                String[] opts = new String[]{"🔄 নতুন পিন সেট করুন", "🔓 মাস্টার পিন মুছুন"};
                new AlertDialog.Builder(this)
                        .setTitle("🔐 মাস্টার পিন সেটিংস")
                        .setItems(opts, (d, which) -> {
                            if (which == 0) {
                                showNewPinInputDialog();
                            } else {
                                DocumentStore.setMasterPin(this, "");
                                refreshMeTab();
                                Toast.makeText(this, "🔓 মাস্টার পিন মুছে ফেলা হয়েছে", Toast.LENGTH_SHORT).show();
                            }
                        })
                        .show();
            });
        }
    }

    private void showNewPinInputDialog() {
        EditText input = new EditText(this);
        input.setHint("৪–৬ ডিজিটের পিন লিখুন");
        input.setInputType(InputType.TYPE_CLASS_NUMBER | InputType.TYPE_NUMBER_VARIATION_PASSWORD);
        new AlertDialog.Builder(this)
                .setTitle("🔐 নতুন মাস্টার পিন সেট করুন")
                .setView(input)
                .setPositiveButton("সংরক্ষণ", (d, w) -> {
                    String pin = input.getText().toString().trim();
                    if (pin.length() < 4 || pin.length() > 6) {
                        Toast.makeText(this, "পিন ৪ থেকে ৬ ডিজিটের হতে হবে!", Toast.LENGTH_SHORT).show();
                        return;
                    }
                    DocumentStore.setMasterPin(this, pin);
                    refreshMeTab();
                    Toast.makeText(this, "✅ মাস্টার পিন সংরক্ষিত হয়েছে!", Toast.LENGTH_SHORT).show();
                })
                .setNegativeButton("বাতিল", null)
                .show();
    }

    private String formatBytes(long bytes) {
        if (bytes >= 1024L * 1024L) {
            return String.format(Locale.getDefault(), "%.2f MB", bytes / (1024.0 * 1024.0));
        }
        return String.format(Locale.getDefault(), "%.1f KB", bytes / 1024.0);
    }

    private void refreshMeTab() {
        SharedPreferences prefs = getSharedPreferences(PREFS_NAME, MODE_PRIVATE);
        tvMeName.setText(prefs.getString("profile_name", "camlab ব্যবহারকারী"));

        int filterIdx = prefs.getInt("default_filter", 1);
        if (filterIdx < 0 || filterIdx >= FILTER_NAMES.length) filterIdx = 1;
        tvPrefFilterVal.setText(FILTER_NAMES[filterIdx] + " ›");

        switchAutoCrop.setChecked(prefs.getBoolean("auto_crop", true));
        switchAutoCapture.setChecked(prefs.getBoolean(InAppCameraActivity.PREF_AUTO_CAPTURE, false));
        tvPrefPdfSizeVal.setText(prefs.getString("pdf_size", "A4") + " ›");
        tvPrefPdfQualityVal.setText(prefs.getString("pdf_quality", "উচ্চ") + " ›");
        tvPrefDocPrefixVal.setText(DocumentStore.getDocNamePrefix(this) + " ›");
        tvPrefMasterPinVal.setText(DocumentStore.getMasterPin(this).isEmpty() ? "সেট নেই ›" : "সেট আছে 🔒 ›");

        DocumentStore.StorageStats stats = DocumentStore.getStorageStats(this);
        double mb = stats.totalBytes / (1024.0 * 1024.0);
        tvMeStorage.setText(String.format(Locale.getDefault(),
                "%dটি ডকুমেন্ট (%d পেজ) • %.2f MB ব্যবহৃত", stats.activeDocCount, stats.totalPages, mb));
        pbMeStorage.setProgress(Math.min(100, Math.max(4, (int) Math.round(mb * 2))));

        long cacheBytes = DocumentStore.getCacheSizeBytes(this);
        tvMeCacheSize.setText("অস্থায়ী ক্যাশ: " + formatBytes(cacheBytes));
    }

    @Override
    protected void onDestroy() {
        super.onDestroy();
        executor.shutdown();
    }
}
