package com.camlab.studio;

import android.Manifest;
import android.content.ActivityNotFoundException;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Color;
import android.graphics.PointF;
import android.graphics.Typeface;
import android.graphics.drawable.BitmapDrawable;
import android.net.Uri;
import android.os.Bundle;
import android.text.InputType;
import android.view.Gravity;
import android.view.View;
import android.widget.Button;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.ImageButton;
import android.widget.HorizontalScrollView;
import android.widget.LinearLayout;
import android.widget.PopupMenu;
import android.widget.ScrollView;
import android.widget.SeekBar;
import android.widget.TextView;
import android.widget.Toast;

import androidx.activity.OnBackPressedCallback;
import androidx.activity.result.ActivityResultLauncher;
import androidx.activity.result.contract.ActivityResultContracts;
import androidx.appcompat.app.AlertDialog;
import androidx.appcompat.app.AppCompatActivity;
import androidx.core.content.ContextCompat;
import androidx.core.content.FileProvider;

import java.io.File;
import java.io.FileInputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.lang.ref.WeakReference;
import java.io.FileOutputStream;
import java.util.ArrayList;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.WeakHashMap;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;

/**
 * Full camlab Document Detail, Enhance & Multi-page Editor backed by DocumentStore.
 */
public class DocScannerActivity extends AppCompatActivity {

    public static final String EXTRA_DOC_ID = "doc_id";
    public static final String EXTRA_AUTO_CAMERA = "auto_camera";
    public static final String EXTRA_AUTO_GALLERY = "auto_gallery";
    public static final String EXTRA_AUTO_PDF = "auto_pdf_import";
    public static final String EXTRA_INITIAL_URIS = "initial_uris";
    public static final String EXTRA_INITIAL_QUADS = "initial_quads";
    public static final String EXTRA_SCAN_MODE = "scan_mode";
    public static final String EXTRA_AUTO_ACTION = "auto_action";

    private String currentDocId = null;
    private String currentDocTitle = "";
    private String currentDocFolder = "";
    private List<String> currentDocTags = new ArrayList<>();
    private String preferredScanMode = "doc";
    private String pendingAutoAction = null;
    private boolean autoCropPref = true;
    private boolean dirty = false;

    private final List<Bitmap> uncroppedPages = new ArrayList<>();
    private final List<Bitmap> rawPages = new ArrayList<>();
    private final List<Bitmap> filteredPages = new ArrayList<>();
    private final List<StagedOriginal> originalSources = new ArrayList<>();
    private int currentPageIdx = 0;
    private int currentFilterMode = 1; // 0=Orig, 1=Magic, 2=B&W, 3=B&W2, 4=Gray, 5=Lighten, 6=Auto
    private float currentBrightness = 0f;
    private float currentContrast = 1.0f;
    private boolean gridMode = false;

    private ImageView ivPreview;
    private TextView tvEmpty;
    private TextView tvCount;
    private TextView tvTitle;
    private View viewerPanel;
    private ScrollView gridScroll;
    private LinearLayout gridContainer;
    private View adjustPanel;
    private SeekBar seekBrightness;
    private SeekBar seekContrast;
    private ImageButton btnPrev, btnNext, btnGridToggle;
    private HorizontalScrollView pageStripScroll;
    private LinearLayout pageStrip;
    private View filterPanel, moreTools, previewProgress;
    private TextView editorStatus;
    private volatile int filterPreviewGeneration;
    private int editRequestGeneration;
    private Bitmap lastFilterPreviewSource;
    private final Map<Bitmap, Bitmap> pageThumbs = new WeakHashMap<>();

    private final Map<Integer, Button> filterButtons = new LinkedHashMap<>();

    private final ExecutorService executor = Executors.newSingleThreadExecutor();
    private final OrderedScanImport scanImports = new OrderedScanImport();
    private Future<?> importWorker;
    private File originalStagingFolder; // Only read/written by the editor worker.
    private StagedOriginal pendingOriginalExport;
    private HdWhitePaperJpeg.Result pendingHdExport;
    private boolean hdPreparing;
    private volatile boolean hdClosed;
    private View importPanel;
    private TextView importStatus;

    private static final class StagedOriginal {
        final File file;
        final String mime;
        final int width, height;
        final long bytes;
        boolean book, autoCropped;
        WeakReference<Bitmap> initialRaw, initialRendered;

        StagedOriginal(File file, BitmapFactory.Options probe) {
            this.file = file;
            this.mime = probe.outMimeType == null ? "application/octet-stream" : probe.outMimeType;
            this.width = probe.outWidth;
            this.height = probe.outHeight;
            this.bytes = file.length();
        }
    }

    private static final class ImportedPage {
        final Bitmap original, raw, filtered;
        final StagedOriginal source;
        ImportedPage(Bitmap original, Bitmap raw, Bitmap filtered, StagedOriginal source) {
            this.original = original;
            this.raw = raw;
            this.filtered = filtered;
            this.source = source;
        }
    }

    private static final class ImageImport {
        final OrderedScanImport.Ticket ticket;
        final List<String> uris, quads;
        final boolean bookSplit, crop;
        final int filter;
        final float brightness, contrast;
        final String autoAction;
        int originalsUnavailable; // UI-thread count of otherwise successful inputs.

        ImageImport(OrderedScanImport.Ticket ticket, List<String> uris, List<String> quads,
                    boolean bookSplit, boolean crop, int filter, float brightness,
                    float contrast, String autoAction) {
            this.ticket = ticket;
            this.uris = uris;
            this.quads = quads;
            this.bookSplit = bookSplit;
            this.crop = crop;
            this.filter = filter;
            this.brightness = brightness;
            this.contrast = contrast;
            this.autoAction = autoAction;
        }
    }

    private ActivityResultLauncher<Intent> cameraLauncher;
    private ActivityResultLauncher<String> galleryLauncher;
    private ActivityResultLauncher<String> pdfImportLauncher;
    private ActivityResultLauncher<String> cameraPermLauncher;
    private ActivityResultLauncher<Intent> originalExportLauncher;
    private ActivityResultLauncher<Intent> hdExportLauncher;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        NativeImageUtils.ensureOpenCV();
        AiDocumentDetector.warmUpAsync(this);
        setContentView(R.layout.activity_doc_scanner);

        SharedPreferences prefs = getSharedPreferences("camlab_prefs", MODE_PRIVATE);
        currentFilterMode = prefs.getInt("default_filter", 1);
        autoCropPref = prefs.getBoolean("auto_crop", true);

        ivPreview = findViewById(R.id.iv_doc_preview);
        tvEmpty = findViewById(R.id.tv_doc_empty);
        tvCount = findViewById(R.id.tv_doc_count);
        tvTitle = findViewById(R.id.tv_doc_title);
        viewerPanel = findViewById(R.id.doc_viewer_panel);
        gridScroll = findViewById(R.id.doc_grid_scroll);
        gridContainer = findViewById(R.id.doc_grid_container);
        adjustPanel = findViewById(R.id.adjust_panel);
        seekBrightness = findViewById(R.id.seek_brightness);
        seekContrast = findViewById(R.id.seek_contrast);
        btnPrev = findViewById(R.id.btn_doc_prev);
        btnNext = findViewById(R.id.btn_doc_next);
        btnGridToggle = findViewById(R.id.btn_doc_grid_toggle);
        pageStripScroll = findViewById(R.id.doc_page_strip_scroll);
        pageStrip = findViewById(R.id.doc_page_strip);
        filterPanel = findViewById(R.id.doc_filter_panel);
        moreTools = findViewById(R.id.doc_more_tools);
        previewProgress = findViewById(R.id.doc_editor_progress);
        editorStatus = findViewById(R.id.doc_editor_status);
        importPanel = findViewById(R.id.doc_import_panel);
        importStatus = findViewById(R.id.tv_doc_import_status);
        findViewById(R.id.btn_doc_cancel_import).setOnClickListener(v -> cancelActiveImport(true));

        filterButtons.put(0, findViewById(R.id.btn_filter_orig));
        filterButtons.put(6, findViewById(R.id.btn_filter_auto));
        filterButtons.put(1, findViewById(R.id.btn_filter_magic));
        filterButtons.put(4, findViewById(R.id.btn_filter_gray));
        filterButtons.put(2, findViewById(R.id.btn_filter_bw));
        filterButtons.put(3, findViewById(R.id.btn_filter_bw2));
        filterButtons.put(5, findViewById(R.id.btn_filter_light));

        for (Map.Entry<Integer, Button> e : filterButtons.entrySet()) {
            final int mode = e.getKey();
            e.getValue().setOnClickListener(v -> setFilter(mode));
        }
        updateFilterButtonsUi();

        cameraLauncher = registerForActivityResult(new ActivityResultContracts.StartActivityForResult(), res -> {
            if (res.getResultCode() == RESULT_OK && res.getData() != null) {
                Intent d = res.getData();
                String mode = d.getStringExtra(InAppCameraActivity.EXTRA_SCAN_MODE);
                boolean isBook = "book".equals(mode);
                ArrayList<String> batch = d.getStringArrayListExtra(InAppCameraActivity.EXTRA_BATCH_URIS);
                ArrayList<String> batchQuads = d.getStringArrayListExtra(InAppCameraActivity.EXTRA_BATCH_QUADS);
                if (batch != null && !batch.isEmpty()) {
                    loadBatchUriPages(batch, batchQuads, isBook);
                } else if (d.getData() != null) {
                    String singleQuad = d.getStringExtra(InAppCameraActivity.EXTRA_SINGLE_QUAD);
                    loadUriPage(d.getData(), NativeImageUtils.parseQuad(singleQuad), isBook);
                }
            }
        });

        galleryLauncher = registerForActivityResult(new ActivityResultContracts.GetContent(), uri -> {
            if (uri != null) {
                loadUriPage(uri, null, false);
            }
        });

        pdfImportLauncher = registerForActivityResult(new ActivityResultContracts.GetContent(), uri -> {
            if (uri != null) {
                importPdfUri(uri);
            }
        });

        originalExportLauncher = registerForActivityResult(new ActivityResultContracts.StartActivityForResult(), res -> {
            StagedOriginal original = pendingOriginalExport;
            pendingOriginalExport = null;
            Uri destination = res.getResultCode() == RESULT_OK && res.getData() != null
                    ? res.getData().getData() : null;
            if (original == null) {
                if (destination != null) Toast.makeText(this,
                        "আগের এডিট সেশন শেষ হয়েছে। মূল ছবি আবার ইমপোর্ট করুন।",
                        Toast.LENGTH_LONG).show();
                return;
            }
            if (destination != null) saveEncodedOriginal(original, destination);
            releaseOriginalIfUnused(original);
        });

        hdExportLauncher = registerForActivityResult(new ActivityResultContracts.StartActivityForResult(), res -> {
            HdWhitePaperJpeg.Result prepared = pendingHdExport;
            pendingHdExport = null;
            Uri destination = res.getResultCode() == RESULT_OK && res.getData() != null
                    ? res.getData().getData() : null;
            if (prepared == null) {
                if (destination != null) Toast.makeText(this,
                        "এডিট সেশন শেষ হয়েছে। পূর্ণ মাপের JPG আবার তৈরি করুন।", Toast.LENGTH_LONG).show();
                return;
            }
            if (destination != null) writeHdWhitePaper(prepared, destination);
            else prepared.file.delete();
        });

        cameraPermLauncher = registerForActivityResult(new ActivityResultContracts.RequestPermission(), granted -> {
            if (granted) launchNativeCamera(preferredScanMode);
            else Toast.makeText(this, "ক্যামেরা পারমিশন প্রয়োজন!", Toast.LENGTH_SHORT).show();
        });

        findViewById(R.id.btn_doc_back).setOnClickListener(v -> leaveEditor());
        getOnBackPressedDispatcher().addCallback(this, new OnBackPressedCallback(true) {
            @Override public void handleOnBackPressed() { leaveEditor(); }
        });
        tvTitle.setOnClickListener(v -> promptRenameDocument());
        tvCount.setOnClickListener(v -> toggleGridView());
        btnGridToggle.setOnClickListener(v -> toggleGridView());
        findViewById(R.id.btn_doc_share).setOnClickListener(v -> showExportShareSheet());
        findViewById(R.id.btn_doc_more).setOnClickListener(this::showMoreMenu);

        btnPrev.setOnClickListener(v -> navigatePage(-1));
        btnNext.setOnClickListener(v -> navigatePage(1));

        findViewById(R.id.btn_doc_autocrop).setOnClickListener(v -> {
            showSinglePage();
            showEditorPanel(null);
            openInteractiveCropDialog();
        });
        findViewById(R.id.btn_doc_rotate).setOnClickListener(v -> {
            showSinglePage();
            rotateCurrentPage();
        });
        findViewById(R.id.btn_doc_filters).setOnClickListener(v -> toggleEditorPanel(filterPanel));
        findViewById(R.id.btn_doc_adjust).setOnClickListener(v -> toggleEditorPanel(adjustPanel));
        findViewById(R.id.btn_doc_rotation_undo).setOnClickListener(v -> replayRotation(false));
        findViewById(R.id.btn_doc_rotation_redo).setOnClickListener(v -> replayRotation(true));
        findViewById(R.id.btn_doc_compare_source).setOnClickListener(v -> compareCropSource());
        findViewById(R.id.btn_doc_more_tools).setOnClickListener(v -> toggleEditorPanel(moreTools));
        findViewById(R.id.btn_doc_erase_hw).setOnClickListener(v -> eraseHandwritingOnCurrentPage());
        findViewById(R.id.btn_doc_moire).setOnClickListener(v -> removeMoireOnCurrentPage());
        findViewById(R.id.btn_doc_hd_restore).setOnClickListener(v -> hdRestoreCurrentPage());
        findViewById(R.id.btn_doc_book_split).setOnClickListener(v -> splitCurrentBookPage());
        findViewById(R.id.btn_doc_eraser).setOnClickListener(v -> eraseSmudgesOnCurrentPage());
        findViewById(R.id.btn_doc_del_page).setOnClickListener(v -> deleteCurrentPage());

        findViewById(R.id.btn_doc_save_store).setOnClickListener(v -> saveToStore(true));
        findViewById(R.id.btn_doc_add_page).setOnClickListener(v -> showAddPageSheet());
        findViewById(R.id.btn_doc_sign).setOnClickListener(v -> showSignAndStampSheet());
        findViewById(R.id.btn_doc_ocr).setOnClickListener(v -> runOcrOnCurrentPage());
        findViewById(R.id.btn_doc_export).setOnClickListener(v -> showExportShareSheet());

        findViewById(R.id.btn_adjust_reset).setOnClickListener(v -> {
            currentBrightness = 0f;
            currentContrast = 1.0f;
            seekBrightness.setProgress(100);
            seekContrast.setProgress(50);
            reapplyFilterAndAdjustToCurrent();
        });

        SeekBar.OnSeekBarChangeListener adjustListener = new SeekBar.OnSeekBarChangeListener() {
            @Override
            public void onProgressChanged(SeekBar seekBar, int progress, boolean fromUser) {
                if (!fromUser) return;
                currentBrightness = seekBrightness.getProgress() - 100f;
                currentContrast = 0.5f + (seekContrast.getProgress() / 100f);
            }

            @Override
            public void onStartTrackingTouch(SeekBar seekBar) {}

            @Override
            public void onStopTrackingTouch(SeekBar seekBar) {
                reapplyFilterAndAdjustToCurrent();
            }
        };
        seekBrightness.setOnSeekBarChangeListener(adjustListener);
        seekContrast.setOnSeekBarChangeListener(adjustListener);
        refreshPreview();

        // Handle launch intents
        Intent launch = getIntent();
        String modeExtra = launch.getStringExtra(EXTRA_SCAN_MODE);
        if (modeExtra != null && !modeExtra.isEmpty()) {
            preferredScanMode = modeExtra;
        }
        pendingAutoAction = launch.getStringExtra(EXTRA_AUTO_ACTION);
        String docIdExtra = launch.getStringExtra(EXTRA_DOC_ID);
        ArrayList<String> initialUris = launch.getStringArrayListExtra(EXTRA_INITIAL_URIS);
        ArrayList<String> initialQuads = launch.getStringArrayListExtra(EXTRA_INITIAL_QUADS);

        if (docIdExtra != null && !docIdExtra.isEmpty()) {
            loadExistingDocument(docIdExtra);
        } else {
            currentDocTitle = DocumentStore.defaultTitle(this);
            tvTitle.setText(currentDocTitle);
            if (initialUris != null && !initialUris.isEmpty()) {
                loadBatchUriPages(initialUris, initialQuads, "book".equals(preferredScanMode));
            } else if (launch.getBooleanExtra(EXTRA_AUTO_CAMERA, false)) {
                checkCameraAndLaunch();
            } else if (launch.getBooleanExtra(EXTRA_AUTO_GALLERY, false)) {
                galleryLauncher.launch("image/*");
            } else if (launch.getBooleanExtra(EXTRA_AUTO_PDF, false)) {
                pdfImportLauncher.launch("application/pdf");
            }
        }
    }

    private void loadExistingDocument(String docId) {
        DocumentStore.DocItem doc = DocumentStore.getById(this, docId);
        if (doc == null) {
            Toast.makeText(this, "ডকুমেন্ট পাওয়া যায়নি", Toast.LENGTH_SHORT).show();
            finish();
            return;
        }
        currentDocId = doc.id;
        currentDocTitle = doc.title;
        currentDocFolder = doc.folder;
        currentDocTags = new ArrayList<>(doc.tags);
        tvTitle.setText(currentDocTitle);

        setEditorBusy(true);
        final int expectedPages = doc.pages.size();
        executor.execute(() -> {
            List<Bitmap> loaded = DocumentStore.loadAllPageBitmaps(this, doc, 1600);
            runOnUiThread(() -> {
                if (isDestroyed() || isFinishing()) return;
                if (loaded.isEmpty() || loaded.size() != expectedPages) {
                    Toast.makeText(this, "সব পেজ খোলা যায়নি। আগের স্ক্যান বদলানো হয়নি।", Toast.LENGTH_LONG).show();
                    finish();
                    return;
                }
                uncroppedPages.clear();
                rawPages.clear();
                filteredPages.clear();
                originalSources.clear();
                for (Bitmap b : loaded) {
                    uncroppedPages.add(b);
                    rawPages.add(b);
                    filteredPages.add(b);
                    originalSources.add(null); // Existing v1 documents only have the rendered page.
                }
                currentPageIdx = 0;
                gridMode = false;
                setEditorBusy(false);
                refreshPreview();
            });
        });
    }

    private void saveToStore(boolean showToast) {
        if (filteredPages.isEmpty()) {
            if (showToast) Toast.makeText(this, "সংরক্ষণের জন্য কোনো পেজ নেই", Toast.LENGTH_SHORT).show();
            return;
        }
        final List<Bitmap> snapshot = new ArrayList<>(filteredPages);
        final String title = currentDocTitle.isEmpty() ? DocumentStore.defaultTitle(this) : currentDocTitle;
        executor.execute(() -> {
            if (!persistPages(snapshot, title)) {
                runOnUiThread(this::showSaveFailure);
                return;
            }
            dirty = false;
            if (showToast) {
                runOnUiThread(() -> Toast.makeText(this, "✅ ডকুমেন্ট সংরক্ষিত হয়েছে!", Toast.LENGTH_SHORT).show());
            }
        });
    }

    private boolean persistPages(List<Bitmap> snapshot, String title) {
        if (currentDocId != null) return DocumentStore.updateDocPages(this, currentDocId, title, snapshot);
        DocumentStore.DocItem created = DocumentStore.createDoc(
                this, title, currentDocFolder, currentDocTags, snapshot);
        if (created == null) return false;
        currentDocId = created.id;
        return true;
    }

    private void showSaveFailure() {
        Toast.makeText(this, "সেভ হয়নি। আগের লাইব্রেরি কপি বদলানো হয়নি।", Toast.LENGTH_LONG).show();
    }

    private void leaveEditor() {
        if (scanImports.isActive()) {
            cancelActiveImport(true);
            return;
        }
        if (previewProgress.getVisibility() == View.VISIBLE) {
            Toast.makeText(this, "এডিট শেষ হওয়া পর্যন্ত অপেক্ষা করুন", Toast.LENGTH_SHORT).show();
            return;
        }
        saveAndFinish();
    }

    private void saveAndFinish() {
        if (dirty && !filteredPages.isEmpty()) {
            final List<Bitmap> snapshot = new ArrayList<>(filteredPages);
            final String title = currentDocTitle.isEmpty() ? DocumentStore.defaultTitle(this) : currentDocTitle;
            if (!persistPages(snapshot, title)) {
                showSaveFailure();
                return;
            }
            dirty = false;
        }
        finish();
    }

    private void promptRenameDocument() {
        EditText input = new EditText(this);
        input.setText(currentDocTitle);
        input.setSelection(currentDocTitle.length());
        new AlertDialog.Builder(this)
                .setTitle("✏️ ডকুমেন্টের নাম পরিবর্তন")
                .setView(input)
                .setPositiveButton("সংরক্ষণ", (d, w) -> {
                    String name = input.getText().toString().trim();
                    if (!name.isEmpty()) {
                        currentDocTitle = name;
                        tvTitle.setText(currentDocTitle);
                        dirty = true;
                        if (currentDocId != null) {
                            DocumentStore.renameDoc(this, currentDocId, name);
                        }
                    }
                })
                .setNegativeButton("বাতিল", null)
                .show();
    }

    private void showAddPageSheet() {
        String[] opts = new String[]{"📷 ক্যামেরা দিয়ে স্ক্যান", "🖼️ গ্যালারি থেকে ছবি", "📄 PDF ফাইল ইমপোর্ট"};
        new AlertDialog.Builder(this)
                .setTitle("➕ নতুন পেজ যোগ করুন")
                .setItems(opts, (d, which) -> {
                    cancelActiveImport(false);
                    pendingAutoAction = null;
                    if (which == 0) checkCameraAndLaunch();
                    else if (which == 1) galleryLauncher.launch("image/*");
                    else pdfImportLauncher.launch("application/pdf");
                })
                .show();
    }

    private void showSignAndStampSheet() {
        if (filteredPages.isEmpty()) {
            Toast.makeText(this, "আগে একটি পেজ যোগ করুন", Toast.LENGTH_SHORT).show();
            return;
        }
        String[] opts = new String[]{
                "✍️ সিগনেচার ও ওয়াটারমার্ক স্টুডিও খুলুন",
                "✅ VERIFIED সিল দিন",
                "🔴 APPROVED সিল দিন",
                "🔵 PAID সিল দিন",
                "🔒 CONFIDENTIAL সিল দিন"
        };
        new AlertDialog.Builder(this)
                .setTitle("✍️ সিগনেচার ও স্ট্যাম্প")
                .setItems(opts, (d, which) -> {
                    if (which == 0) {
                        openCurrentPageInWatermarkStudio();
                        return;
                    }
                    String label = which == 1 ? "VERIFIED" : (which == 2 ? "APPROVED" : (which == 3 ? "PAID" : "CONFIDENTIAL"));
                    executor.execute(() -> {
                        Bitmap stamped = NativeImageUtils.drawOfficialStamp(filteredPages.get(currentPageIdx), label);
                        runOnUiThread(() -> {
                            filteredPages.set(currentPageIdx, stamped);
                            rawPages.set(currentPageIdx, stamped);
                            dirty = true;
                            refreshPreview();
                            Toast.makeText(this, "✅ " + label + " স্ট্যাম্প যুক্ত হয়েছে!", Toast.LENGTH_SHORT).show();
                        });
                    });
                })
                .show();
    }

    private void showExportShareSheet() {
        if (filteredPages.isEmpty()) {
            Toast.makeText(this, "প্রথমে অন্তত একটি ডকুমেন্ট পেজ যোগ করুন!", Toast.LENGTH_SHORT).show();
            return;
        }
        StagedOriginal original = originalSources.get(currentPageIdx);
        List<String> opts = new ArrayList<>();
        Collections.addAll(opts,
                "📄 PDF হিসেবে শেয়ার / সেভ",
                "🖼️ সম্পাদিত পেজ JPG হিসেবে সেভ",
                "📜 লং ইমেজ (সব পেজ একসাথে)",
                "📝 সব পৃষ্ঠা সম্পাদনাযোগ্য Word (.docx)",
                "🖨️ সরাসরি প্রিন্ট করুন",
                "🔎 সার্চযোগ্য PDF (বাংলা + ইংরেজি)");
        HdWhitePaperPolicy.Availability hd = hdAvailability(original, currentPageIdx);
        opts.add(hd == HdWhitePaperPolicy.Availability.READY
                ? "মূল রেজোলিউশনে সাদা কাগজ JPG" : "মূল রেজোলিউশন JPG · কেন পাওয়া যাচ্ছে না?");
        opts.add("বর্তমান পৃষ্ঠার OCR লেখা দেখুন");
        if (original != null) opts.add("মূল ছবি হুবহু সংরক্ষণ");
        new AlertDialog.Builder(this)
                .setTitle("📤 শেয়ার ও এক্সপোর্ট")
                .setItems(opts.toArray(new String[0]), (d, which) -> {
                    if (which == 0) saveCurrentPdf();
                    else if (which == 1) saveCurrentJpg();
                    else if (which == 2) saveLongImage();
                    else if (which == 3) confirmStructuredWord();
                    else if (which == 4) printCurrentPage();
                    else if (which == 5) saveSearchablePdf();
                    else if (which == 6) requestHdWhitePaper(original);
                    else if (which == 7) runOcrOnCurrentPage();
                    else if (original != null) chooseOriginalDestination(original);
                })
                .show();
    }

    private HdWhitePaperPolicy.Availability hdAvailability(StagedOriginal original, int index) {
        boolean hasSource = original != null && index >= 0 && index < originalSources.size()
                && originalSources.get(index) == original && original.file.isFile();
        if (!hasSource) return HdWhitePaperPolicy.Availability.SOURCE_MISSING;
        boolean edited = original.initialRaw == null || original.initialRendered == null
                || original.initialRaw.get() != rawPages.get(index)
                || original.initialRendered.get() != filteredPages.get(index);
        return HdWhitePaperPolicy.availability(true, original.book, original.autoCropped, edited,
                original.mime, original.width, original.height);
    }

    private String hdUnavailableMessage(HdWhitePaperPolicy.Availability reason) {
        switch (reason) {
            case SOURCE_MISSING:
                return "এই এডিট সেশনে মূল ছবি নেই। পুরনো ডকুমেন্ট বা PDF থেকে নয়, মূল JPEG আবার ইমপোর্ট করুন।";
            case BOOK:
                return "বইয়ের ভাগ করা পেজের এডিট পূর্ণ মাপে পুনরায় করা যায় না। একটি পূর্ণ ছবি আলাদা করে ইমপোর্ট করুন।";
            case AUTO_CROPPED:
                return "অটো ক্রপ করা পেজের জন্য এটি নেই। সেটিংসে অটো ক্রপ বন্ধ করে মূল JPEG আবার ইমপোর্ট করুন।";
            case EDITED:
                return "আগের ক্রপ, ঘোরানো বা অন্য এডিট পূর্ণ মাপে পুনরায় করা যায় না। এডিট না-করা JPEG ব্যবহার করুন।";
            case JPEG_ONLY:
                return "পূর্ণ মাপের সাদা কাগজ এক্সপোর্ট এখন শুধু JPEG-এর জন্য।";
            case DIMENSIONS:
                return "ছবিটি ১২.৫ মেগাপিক্সেল বা ৫০০০-পিক্সেল প্রান্তের সীমার বাইরে। নিচের মাপের স্বাভাবিক JPG বা মূল ফাইল সেভ করুন।";
            case MEMORY:
                return "পূর্ণ মাপের ছবি তৈরির জন্য এখন যথেষ্ট মেমরি নেই। স্বাভাবিক JPG বা মূল ফাইল সেভ করতে পারেন।";
            default:
                return "পূর্ণ মাপের JPG তৈরি হয়নি।";
        }
    }

    private void requestHdWhitePaper(StagedOriginal original) {
        HdWhitePaperPolicy.Availability eligibility = hdAvailability(original, currentPageIdx);
        if (eligibility != HdWhitePaperPolicy.Availability.READY) {
            new AlertDialog.Builder(this).setTitle("মূল রেজোলিউশন JPG")
                    .setMessage(hdUnavailableMessage(eligibility)).setPositiveButton("ঠিক আছে", null).show();
            return;
        }
        if (hdPreparing || pendingHdExport != null) {
            Toast.makeText(this, "আগের পূর্ণ মাপের এক্সপোর্ট চলছে…", Toast.LENGTH_SHORT).show();
            return;
        }
        new AlertDialog.Builder(this).setTitle("মূল রেজোলিউশনে সাদা কাগজ JPG")
                .setMessage("পুরো JPEG-এ সাদা কাগজ ফিল্টার প্রয়োগ হবে। ছবিটি ছোট করা হবে না; "
                        + "EXIF অনুযায়ী সোজা হবে। এটি নতুন JPG, তাই মূল ফাইলের মেটাডেটা কপি হবে না।")
                .setNegativeButton("বাতিল", null)
                .setPositiveButton("JPG তৈরি করুন", (dialog, button) -> prepareHdWhitePaper(original))
                .show();
    }

    private void prepareHdWhitePaper(StagedOriginal original) {
        if (hdPreparing || pendingHdExport != null
                || hdAvailability(original, currentPageIdx) != HdWhitePaperPolicy.Availability.READY) return;
        hdPreparing = true;
        Toast.makeText(this, "মূল রেজোলিউশনে সাদা কাগজ JPG তৈরি হচ্ছে…", Toast.LENGTH_SHORT).show();
        executor.execute(() -> {
            HdWhitePaperJpeg.Result result;
            try {
                result = HdWhitePaperJpeg.render(getApplicationContext(), original.file, original.bytes,
                        original.width, original.height, () -> !hdClosed);
            } catch (IOException | RuntimeException error) {
                runOnUiThread(() -> {
                    hdPreparing = false;
                    if (!isFinishing() && !isDestroyed()) {
                        String message = error instanceof HdWhitePaperJpeg.Rejected
                                ? hdUnavailableMessage(((HdWhitePaperJpeg.Rejected) error).reason)
                                : "পূর্ণ মাপের JPG তৈরি হয়নি। মূল ছবি বা স্বাভাবিক JPG সেভ করতে পারেন।";
                        Toast.makeText(this, message, Toast.LENGTH_LONG).show();
                    }
                });
                return;
            }
            runOnUiThread(() -> {
                hdPreparing = false;
                if (isFinishing() || isDestroyed()) {
                    result.file.delete();
                    return;
                }
                if (previewProgress.getVisibility() == View.VISIBLE
                        || hdAvailability(original, currentPageIdx) != HdWhitePaperPolicy.Availability.READY) {
                    result.file.delete();
                    Toast.makeText(this, "পেজ বদলেছে। নতুন পেজ থেকে আবার এক্সপোর্ট চালু করুন।",
                            Toast.LENGTH_LONG).show();
                    return;
                }
                pendingHdExport = result;
                Intent picker = new Intent(Intent.ACTION_CREATE_DOCUMENT)
                        .addCategory(Intent.CATEGORY_OPENABLE)
                        .setType("image/jpeg")
                        .putExtra(Intent.EXTRA_TITLE, "CamLab_WhitePaper_" + result.width + "x" + result.height
                                + "_" + System.currentTimeMillis() + ".jpg");
                try {
                    hdExportLauncher.launch(picker);
                } catch (ActivityNotFoundException e) {
                    pendingHdExport = null;
                    result.file.delete();
                    Toast.makeText(this, "ফাইল সংরক্ষণের অ্যাপ পাওয়া যায়নি", Toast.LENGTH_LONG).show();
                }
            });
        });
    }

    private void writeHdWhitePaper(HdWhitePaperJpeg.Result prepared, Uri destination) {
        executor.execute(() -> {
            try (InputStream in = new FileInputStream(prepared.file);
                 OutputStream out = getContentResolver().openOutputStream(destination, "w")) {
                if (out == null) throw new IOException("Destination is not writable");
                EncodedScanStaging.copyExact(in, out, prepared.bytes);
            } catch (IOException | RuntimeException e) {
                runOnUiThread(() -> {
                    if (!isFinishing() && !isDestroyed()) Toast.makeText(this,
                            "JPG সংরক্ষিত হয়নি। গন্তব্যে অসম্পূর্ণ ফাইল থাকতে পারে।",
                            Toast.LENGTH_LONG).show();
                });
                return;
            } finally {
                prepared.file.delete();
            }
            runOnUiThread(() -> {
                if (!isFinishing() && !isDestroyed()) Toast.makeText(this, "সাদা কাগজ JPG সংরক্ষিত · "
                        + prepared.width + " × " + prepared.height + " পিক্সেল", Toast.LENGTH_LONG).show();
            });
        });
    }

    private void chooseOriginalDestination(StagedOriginal original) {
        new AlertDialog.Builder(this)
                .setTitle("মূল ছবি হুবহু সংরক্ষণ")
                .setMessage(original.width + " × " + original.height
                        + " পিক্সেলের মূল ছবি। ক্রপ বা ফিল্টার থাকবে না। ছবিতে লোকেশন বা অন্য মেটাডেটা থাকলে সেটিও সংরক্ষণ হবে।")
                .setNegativeButton("বাতিল", null)
                .setPositiveButton("ফাইলের জায়গা বাছুন", (dialog, button) -> {
                    pendingOriginalExport = original;
                    Intent destination = new Intent(Intent.ACTION_CREATE_DOCUMENT)
                            .addCategory(Intent.CATEGORY_OPENABLE)
                            .setType(original.mime)
                            .putExtra(Intent.EXTRA_TITLE, "CamLab_Original_" + System.currentTimeMillis()
                                    + EncodedScanStaging.extension(original.mime));
                    try {
                        originalExportLauncher.launch(destination);
                    } catch (ActivityNotFoundException e) {
                        pendingOriginalExport = null;
                        Toast.makeText(this, "ফাইল সংরক্ষণের অ্যাপ পাওয়া যায়নি", Toast.LENGTH_LONG).show();
                    }
                }).show();
    }

    private void saveEncodedOriginal(StagedOriginal original, Uri destination) {
        executor.execute(() -> {
            try (InputStream in = new FileInputStream(original.file);
                 OutputStream out = getContentResolver().openOutputStream(destination, "w")) {
                if (out == null) throw new IOException("Destination is not writable");
                EncodedScanStaging.copyExact(in, out, original.bytes);
            } catch (IOException | RuntimeException e) {
                runOnUiThread(() -> {
                    if (!isFinishing() && !isDestroyed()) Toast.makeText(this,
                            "মূল ছবি সংরক্ষিত হয়নি। গন্তব্যে অসম্পূর্ণ ফাইল থাকতে পারে।",
                            Toast.LENGTH_LONG).show();
                });
                return;
            }
            runOnUiThread(() -> {
                if (!isFinishing() && !isDestroyed()) Toast.makeText(this,
                        "মূল ছবি বদলানো ছাড়া সংরক্ষিত হয়েছে", Toast.LENGTH_SHORT).show();
            });
        });
    }

    private void releaseOriginalIfUnused(StagedOriginal original) {
        if (original != null && original != pendingOriginalExport && !originalSources.contains(original)) {
            // File deletion follows any pending export on the same worker.
            executor.execute(original.file::delete);
        }
    }

    private void showMoreMenu(View anchor) {
        PopupMenu pm = new PopupMenu(this, anchor);
        DocumentStore.DocItem existing = currentDocId != null ? DocumentStore.getById(this, currentDocId) : null;
        boolean isLocked = existing != null && existing.locked;

        pm.getMenu().add(0, 11, 0, "📖 রিডারে পড়ুন");
        pm.getMenu().add(0, 15, 1, "🌟 AI সুপার ফিল্টার");
        pm.getMenu().add(0, 14, 2, "📐 কার্ভ ফ্ল্যাটেন");
        pm.getMenu().add(0, 1, 3, "✏️ রিনেম করুন");
        pm.getMenu().add(0, 2, 4, "📁 ফোল্ডারে সরান");
        pm.getMenu().add(0, 3, 5, "🏷️ ট্যাগ যুক্ত করুন");
        pm.getMenu().add(0, 7, 6, "📝 হাতের লেখা মোছা");
        pm.getMenu().add(0, 12, 7, "🧼 ওয়াটারমার্ক রিমুভ");
        pm.getMenu().add(0, 13, 8, "🖼️ ছবি রিস্টোর");
        pm.getMenu().add(0, 8, 9, "📺 মোয়ারে রিমুভ");
        pm.getMenu().add(0, 9, 10, "✨ HD রিস্টোর");
        pm.getMenu().add(0, 10, 11, isLocked ? "🔓 পিন আনলক করুন" : "🔒 পিন লক করুন");
        pm.getMenu().add(0, 4, 12, "📑 PDF টুলস (কম্প্রেস/স্প্লিট)");
        pm.getMenu().add(0, 5, 13, "🖨️ প্রিন্ট করুন");
        pm.getMenu().add(0, 6, 14, "🗑️ ট্র্যাশে পাঠান");
        pm.setOnMenuItemClickListener(item -> {
            int id = item.getItemId();
            if (id == 11) {
                if (currentDocId == null && !filteredPages.isEmpty()) {
                    DocumentStore.DocItem created = DocumentStore.createDoc(
                            this,
                            currentDocTitle.isEmpty() ? DocumentStore.defaultTitle(this) : currentDocTitle,
                            currentDocFolder,
                            currentDocTags,
                            new ArrayList<>(filteredPages)
                    );
                    if (created == null) {
                        showSaveFailure();
                        return true;
                    }
                    currentDocId = created.id;
                    dirty = false;
                }
                Intent ri = new Intent(this, DocumentReaderActivity.class);
                if (currentDocId != null) ri.putExtra(DocumentReaderActivity.EXTRA_DOC_ID, currentDocId);
                startActivity(ri);
            } else if (id == 15) applyAiSuperFilterOnCurrentPage();
            else if (id == 14) dewarpCurrentPage();
            else if (id == 1) promptRenameDocument();
            else if (id == 2) promptMoveFolder();
            else if (id == 3) promptTagsDialog();
            else if (id == 7) eraseHandwritingOnCurrentPage();
            else if (id == 12) removeWatermarkOnCurrentPage();
            else if (id == 13) restorePhotoOnCurrentPage();
            else if (id == 8) removeMoireOnCurrentPage();
            else if (id == 9) hdRestoreCurrentPage();
            else if (id == 10) togglePinLockForCurrentDoc();
            else if (id == 4) startActivity(new Intent(this, PdfToolsActivity.class));
            else if (id == 5) printCurrentPage();
            else if (id == 6) {
                if (currentDocId != null) {
                    DocumentStore.moveToTrash(this, currentDocId);
                    Toast.makeText(this, "🗑️ ট্র্যাশে পাঠানো হয়েছে", Toast.LENGTH_SHORT).show();
                    dirty = false;
                    finish();
                } else {
                    finish();
                }
            }
            return true;
        });
        pm.show();
    }

    private void openCurrentPageInWatermarkStudio() {
        if (filteredPages.isEmpty()) {
            startActivity(new Intent(this, WatermarkActivity.class));
            return;
        }
        final Bitmap pageBmp = filteredPages.get(currentPageIdx);
        executor.execute(() -> {
            Intent intent = new Intent(this, WatermarkActivity.class);
            try {
                File tmp = new File(getCacheDir(), "wm_edit_" + System.currentTimeMillis() + ".jpg");
                try (FileOutputStream fos = new FileOutputStream(tmp)) {
                    pageBmp.compress(Bitmap.CompressFormat.JPEG, 95, fos);
                }
                Uri uri = FileProvider.getUriForFile(this, getPackageName() + ".fileprovider", tmp);
                intent.putExtra(WatermarkActivity.EXTRA_IMAGE_URI, uri.toString());
            } catch (Exception ignored) {}
            runOnUiThread(() -> startActivity(intent));
        });
    }

    private void togglePinLockForCurrentDoc() {
        if (currentDocId == null) {
            if (filteredPages.isEmpty()) {
                Toast.makeText(this, "আগে একটি পেজ যোগ করুন", Toast.LENGTH_SHORT).show();
                return;
            }
            DocumentStore.DocItem created = DocumentStore.createDoc(
                    this,
                    currentDocTitle.isEmpty() ? DocumentStore.defaultTitle(this) : currentDocTitle,
                    currentDocFolder,
                    currentDocTags,
                    new ArrayList<>(filteredPages)
            );
            if (created == null) {
                showSaveFailure();
                return;
            }
            currentDocId = created.id;
            dirty = false;
        }
        DocumentStore.DocItem doc = DocumentStore.getById(this, currentDocId);
        if (doc == null) return;
        String masterPin = DocumentStore.getMasterPin(this);

        if (doc.locked) {
            EditText input = new EditText(this);
            input.setHint("মাস্টার পিন দিন");
            input.setInputType(InputType.TYPE_CLASS_NUMBER | InputType.TYPE_NUMBER_VARIATION_PASSWORD);
            new AlertDialog.Builder(this)
                    .setTitle("🔓 ডকুমেন্ট আনলক করুন")
                    .setView(input)
                    .setPositiveButton("আনলক", (d, w) -> {
                        String entered = input.getText().toString().trim();
                        if (masterPin.isEmpty() || masterPin.equals(entered)) {
                            DocumentStore.setDocLocked(this, doc.id, false);
                            Toast.makeText(this, "🔓 ডকুমেন্ট আনলক করা হয়েছে!", Toast.LENGTH_SHORT).show();
                        } else {
                            Toast.makeText(this, "❌ ভুল পিন!", Toast.LENGTH_SHORT).show();
                        }
                    })
                    .setNegativeButton("বাতিল", null)
                    .show();
        } else {
            if (masterPin.isEmpty()) {
                EditText input = new EditText(this);
                input.setHint("৪–৬ ডিজিটের নতুন মাস্টার পিন লিখুন");
                input.setInputType(InputType.TYPE_CLASS_NUMBER | InputType.TYPE_NUMBER_VARIATION_PASSWORD);
                new AlertDialog.Builder(this)
                        .setTitle("🔐 মাস্টার পিন সেট ও লক করুন")
                        .setMessage("প্রথমবার লক করার জন্য একটি ৪–৬ ডিজিটের পিন সেট করুন:")
                        .setView(input)
                        .setPositiveButton("সেট ও লক", (d, w) -> {
                            String pin = input.getText().toString().trim();
                            if (pin.length() < 4 || pin.length() > 6) {
                                Toast.makeText(this, "পিন ৪ থেকে ৬ ডিজিটের হতে হবে!", Toast.LENGTH_SHORT).show();
                                return;
                            }
                            DocumentStore.setMasterPin(this, pin);
                            DocumentStore.setDocLocked(this, doc.id, true);
                            Toast.makeText(this, "🔒 পিন সেট ও ডকুমেন্ট লক করা হয়েছে!", Toast.LENGTH_SHORT).show();
                        })
                        .setNegativeButton("বাতিল", null)
                        .show();
            } else {
                DocumentStore.setDocLocked(this, doc.id, true);
                Toast.makeText(this, "🔒 ডকুমেন্ট পিন লক করা হয়েছে!", Toast.LENGTH_SHORT).show();
            }
        }
    }

    private void promptMoveFolder() {
        List<String> folders = DocumentStore.getFolders(this);
        List<String> options = new ArrayList<>();
        options.add("সকল ডকুমেন্ট (মূল ফোল্ডার)");
        options.addAll(folders);
        new AlertDialog.Builder(this)
                .setTitle("📁 ফোল্ডার নির্বাচন করুন")
                .setItems(options.toArray(new String[0]), (d, which) -> {
                    currentDocFolder = which == 0 ? "" : folders.get(which - 1);
                    if (currentDocId != null) {
                        DocumentStore.moveDocToFolder(this, currentDocId, currentDocFolder);
                    }
                    dirty = true;
                    Toast.makeText(this, "✅ ফোল্ডার আপডেট হয়েছে", Toast.LENGTH_SHORT).show();
                })
                .show();
    }

    private void promptTagsDialog() {
        boolean[] checked = new boolean[DocumentStore.DEFAULT_TAGS.length];
        for (int i = 0; i < DocumentStore.DEFAULT_TAGS.length; i++) {
            checked[i] = currentDocTags.contains(DocumentStore.DEFAULT_TAGS[i]);
        }
        new AlertDialog.Builder(this)
                .setTitle("🏷️ ট্যাগ নির্বাচন করুন")
                .setMultiChoiceItems(DocumentStore.DEFAULT_TAGS, checked, (d, which, isChecked) -> checked[which] = isChecked)
                .setPositiveButton("সংরক্ষণ", (d, w) -> {
                    currentDocTags.clear();
                    for (int i = 0; i < DocumentStore.DEFAULT_TAGS.length; i++) {
                        if (checked[i]) currentDocTags.add(DocumentStore.DEFAULT_TAGS[i]);
                    }
                    if (currentDocId != null) {
                        DocumentStore.setDocTags(this, currentDocId, currentDocTags);
                    }
                    dirty = true;
                    Toast.makeText(this, "✅ ট্যাগ সংরক্ষিত হয়েছে", Toast.LENGTH_SHORT).show();
                })
                .setNegativeButton("বাতিল", null)
                .show();
    }

    private void toggleGridView() {
        if (filteredPages.isEmpty()) return;
        gridMode = !gridMode;
        if (gridMode) showEditorPanel(null);
        refreshPreview();
    }

    private void navigatePage(int delta) {
        if (filteredPages.isEmpty()) return;
        currentPageIdx = Math.max(0, Math.min(filteredPages.size() - 1, currentPageIdx + delta));
        refreshPreview();
    }

    private void deleteCurrentPage() {
        if (filteredPages.isEmpty()) return;
        if (currentPageIdx < uncroppedPages.size()) uncroppedPages.remove(currentPageIdx);
        rawPages.remove(currentPageIdx);
        filteredPages.remove(currentPageIdx);
        releaseOriginalIfUnused(originalSources.remove(currentPageIdx));
        if (currentPageIdx >= filteredPages.size() && currentPageIdx > 0) {
            currentPageIdx = filteredPages.size() - 1;
        }
        dirty = true;
        refreshPreview();
        Toast.makeText(this, "🗑️ পেজ মুছে ফেলা হয়েছে", Toast.LENGTH_SHORT).show();
    }

    private boolean bookSplitRunning;

    private void splitCurrentBookPage() {
        if (bookSplitRunning) return;
        if (rawPages.isEmpty()) {
            Toast.makeText(this, "আগে একটি বইয়ের পেজ স্ক্যান করুন!", Toast.LENGTH_SHORT).show();
            return;
        }
        final int pageIndex = currentPageIdx;
        final Bitmap src = rawPages.get(pageIndex);
        final Bitmap rendered = filteredPages.get(pageIndex);
        if (src.getWidth() < 2 || src.getHeight() < 2
                || (long) src.getWidth() * src.getHeight() > BookGutter.MAX_PIXELS) {
            Toast.makeText(this, "এই ছবির মাপে বই ভাগ করা যায় না (সর্বোচ্চ ৪ মেগাপিক্সেল)।",
                    Toast.LENGTH_LONG).show();
            return;
        }
        LinearLayout controls = new LinearLayout(this);
        controls.setOrientation(LinearLayout.VERTICAL);
        int pad = Math.round(12 * getResources().getDisplayMetrics().density);
        controls.setPadding(pad, pad, pad, pad);
        android.widget.CheckBox horizontal = new android.widget.CheckBox(this);
        horizontal.setText("উপর-নিচে ভাগ করুন");
        horizontal.setChecked(src.getHeight() > src.getWidth());
        android.widget.CheckBox reverse = new android.widget.CheckBox(this);
        reverse.setText("পড়ার ক্রম উল্টান");
        SeekBar gutter = new SeekBar(this);
        gutter.setMax(BookGutter.MAX_PERCENT - BookGutter.MIN_PERCENT);
        gutter.setProgress(50 - BookGutter.MIN_PERCENT);
        TextView label = new TextView(this);
        gutter.setContentDescription("বইয়ের মাঝের ভাগের অবস্থান");
        View preview = new View(this) {
            private final android.graphics.Paint photo = new android.graphics.Paint(android.graphics.Paint.FILTER_BITMAP_FLAG);
            private final android.graphics.Paint line = new android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG);

            @Override protected void onDraw(android.graphics.Canvas canvas) {
                float scale = Math.min((float) getWidth() / src.getWidth(), (float) getHeight() / src.getHeight());
                float w = src.getWidth() * scale, h = src.getHeight() * scale;
                float x = (getWidth() - w) / 2f, y = (getHeight() - h) / 2f;
                canvas.drawBitmap(src, null, new android.graphics.RectF(x, y, x + w, y + h), photo);
                boolean vertical = !horizontal.isChecked();
                BookGutter.Part part = BookGutter.split(src.getWidth(), src.getHeight(), vertical,
                        BookGutter.MIN_PERCENT + gutter.getProgress(), false)[0];
                float a = x + part.width * scale, b = y + part.height * scale;
                line.setColor(Color.BLACK);
                line.setStrokeWidth(pad / 4f);
                canvas.drawLine(vertical ? a : x, vertical ? y : b, vertical ? a : x + w, vertical ? y + h : b, line);
                line.setColor(Color.YELLOW);
                line.setStrokeWidth(pad / 7f);
                canvas.drawLine(vertical ? a : x, vertical ? y : b, vertical ? a : x + w, vertical ? y + h : b, line);
            }
        };
        Runnable refresh = () -> {
            label.setText("ভাগ: " + (BookGutter.MIN_PERCENT + gutter.getProgress()) + "% · "
                    + (horizontal.isChecked() ? (reverse.isChecked() ? "নিচ → উপর" : "উপর → নিচ")
                    : (reverse.isChecked() ? "ডান → বাম" : "বাম → ডান")));
            preview.invalidate();
        };
        gutter.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onProgressChanged(SeekBar bar, int value, boolean user) { refresh.run(); }
            @Override public void onStartTrackingTouch(SeekBar bar) {}
            @Override public void onStopTrackingTouch(SeekBar bar) {}
        });
        horizontal.setOnCheckedChangeListener((button, checked) -> refresh.run());
        reverse.setOnCheckedChangeListener((button, checked) -> refresh.run());
        controls.addView(preview, new LinearLayout.LayoutParams(-1, Math.round(180 * getResources().getDisplayMetrics().density)));
        controls.addView(label);
        controls.addView(gutter);
        controls.addView(horizontal);
        controls.addView(reverse);
        TextView note = new TextView(this);
        note.setText("মূল স্প্রেড রেখে তার পরে দুই পৃষ্ঠা যোগ হবে। এই টুল সোজা ভাগ করে, বইয়ের বাঁক সমান করে না।");
        controls.addView(note);
        ScrollView scroll = new ScrollView(this);
        scroll.addView(controls);
        refresh.run();
        new AlertDialog.Builder(this).setTitle("বইয়ের পৃষ্ঠা ভাগ করুন").setView(scroll)
                .setNegativeButton("বাতিল", null)
                .setPositiveButton("দুই পৃষ্ঠা যোগ করুন", (dialog, which) -> appendBookPages(pageIndex,
                        src, rendered, !horizontal.isChecked(), BookGutter.MIN_PERCENT + gutter.getProgress(),
                        reverse.isChecked())).show();
    }

    private void appendBookPages(int pageIndex, Bitmap src, Bitmap rendered, boolean vertical, int percent,
                                 boolean reverse) {
        if (bookSplitRunning) return;
        bookSplitRunning = true;
        executor.execute(() -> {
            try {
                BookGutter.Part[] parts = BookGutter.split(src.getWidth(), src.getHeight(), vertical, percent, reverse);
                Bitmap[] pages = new Bitmap[2];
                Bitmap[] adjusted = new Bitmap[2];
                if (rendered.getWidth() != src.getWidth() || rendered.getHeight() != src.getHeight()) {
                    throw new IllegalArgumentException("Edited spread geometry differs");
                }
                for (int i = 0; i < pages.length; i++) {
                    BookGutter.Part p = parts[i];
                    pages[i] = Bitmap.createBitmap(src, p.x, p.y, p.width, p.height);
                    adjusted[i] = rendered != src
                            ? Bitmap.createBitmap(rendered, p.x, p.y, p.width, p.height) : pages[i];
                }
                runOnUiThread(() -> {
                    bookSplitRunning = false;
                    if (isFinishing() || isDestroyed()) return;
                    if (pageIndex >= rawPages.size() || rawPages.get(pageIndex) != src
                            || filteredPages.get(pageIndex) != rendered) {
                        Toast.makeText(this, "স্প্রেড বদলেছে। আবার ভাগ করুন।", Toast.LENGTH_SHORT).show();
                        return;
                    }
                    for (int i = 0; i < pages.length; i++) {
                        int at = pageIndex + 1 + i;
                        uncroppedPages.add(at, pages[i]);
                        rawPages.add(at, pages[i]);
                        filteredPages.add(at, adjusted[i]);
                        // The untouched spread retains its source and export rights.
                        originalSources.add(at, null);
                    }
                    currentPageIdx = pageIndex + 1;
                    dirty = true;
                    refreshPreview();
                });
            } catch (RuntimeException | OutOfMemoryError error) {
                runOnUiThread(() -> {
                    bookSplitRunning = false;
                    if (!isFinishing() && !isDestroyed()) Toast.makeText(this,
                            "বইয়ের পৃষ্ঠা ভাগ করা যায়নি। মূল পৃষ্ঠা অক্ষত আছে।", Toast.LENGTH_LONG).show();
                });
            }
        });
    }

    private void eraseSmudgesOnCurrentPage() {
        if (filteredPages.isEmpty()) {
            Toast.makeText(this, "আগে একটি ডকুমেন্ট স্ক্যান করুন!", Toast.LENGTH_SHORT).show();
            return;
        }
        executor.execute(() -> {
            Bitmap cleaned = NativeImageUtils.smartEraseClean(filteredPages.get(currentPageIdx));
            runOnUiThread(() -> {
                filteredPages.set(currentPageIdx, cleaned);
                dirty = true;
                refreshPreview();
                Toast.makeText(this, "🧹 স্মার্ট ইরেজার: দাগ ও ছায়া পরিষ্কার হয়েছে!", Toast.LENGTH_SHORT).show();
            });
        });
    }

    private void eraseHandwritingOnCurrentPage() {
        if (filteredPages.isEmpty()) {
            Toast.makeText(this, "আগে একটি ডকুমেন্ট বা প্রশ্নপত্র নিন!", Toast.LENGTH_SHORT).show();
            return;
        }
        Toast.makeText(this, "📝 হাতের লেখা মোছা হচ্ছে...", Toast.LENGTH_SHORT).show();
        final int idx = currentPageIdx;
        final Bitmap src = rawPages.get(idx);
        executor.execute(() -> {
            Bitmap cleaned = NativeImageUtils.eraseHandwriting(src);
            runOnUiThread(() -> {
                if (idx < filteredPages.size()) {
                    rawPages.set(idx, cleaned);
                    filteredPages.set(idx, cleaned);
                    dirty = true;
                    refreshPreview();
                    Toast.makeText(this, "📝 হাতের লেখা মোছা সম্পন্ন — পরিষ্কার প্রশ্নপত্র তৈরি!", Toast.LENGTH_SHORT).show();
                }
            });
        });
    }

    private void removeMoireOnCurrentPage() {
        if (filteredPages.isEmpty()) {
            Toast.makeText(this, "আগে একটি স্ক্রিন বা ডকুমেন্ট ছবি নিন!", Toast.LENGTH_SHORT).show();
            return;
        }
        Toast.makeText(this, "📺 স্ক্রিন মোয়ারে রিমুভ হচ্ছে...", Toast.LENGTH_SHORT).show();
        final int idx = currentPageIdx;
        final Bitmap src = filteredPages.get(idx);
        executor.execute(() -> {
            Bitmap cleaned = NativeImageUtils.removeMoire(src);
            runOnUiThread(() -> {
                if (idx < filteredPages.size()) {
                    rawPages.set(idx, cleaned);
                    filteredPages.set(idx, cleaned);
                    dirty = true;
                    refreshPreview();
                    Toast.makeText(this, "📺 স্ক্রিন মোয়ারে রিমুভ সম্পন্ন!", Toast.LENGTH_SHORT).show();
                }
            });
        });
    }

    private void hdRestoreCurrentPage() {
        if (filteredPages.isEmpty()) {
            Toast.makeText(this, "আগে একটি ডকুমেন্ট ছবি নিন!", Toast.LENGTH_SHORT).show();
            return;
        }
        Toast.makeText(this, "✨ HD শার্প রিস্টোর হচ্ছে...", Toast.LENGTH_SHORT).show();
        final int idx = currentPageIdx;
        final Bitmap src = filteredPages.get(idx);
        executor.execute(() -> {
            Bitmap restored = NativeImageUtils.hdRestoreSharpen(src);
            runOnUiThread(() -> {
                if (idx < filteredPages.size()) {
                    rawPages.set(idx, restored);
                    filteredPages.set(idx, restored);
                    dirty = true;
                    refreshPreview();
                    Toast.makeText(this, "✨ HD শার্প রিস্টোর সম্পন্ন!", Toast.LENGTH_SHORT).show();
                }
            });
        });
    }

    private void removeWatermarkOnCurrentPage() {
        if (filteredPages.isEmpty()) {
            Toast.makeText(this, "আগে একটি ডকুমেন্ট ছবি নিন!", Toast.LENGTH_SHORT).show();
            return;
        }
        Toast.makeText(this, "🧼 ওয়াটারমার্ক সরানো হচ্ছে...", Toast.LENGTH_SHORT).show();
        final int idx = currentPageIdx;
        final Bitmap src = rawPages.get(idx);
        executor.execute(() -> {
            Bitmap cleaned = NativeImageUtils.removeWatermark(src);
            runOnUiThread(() -> {
                if (idx < filteredPages.size()) {
                    rawPages.set(idx, cleaned);
                    filteredPages.set(idx, cleaned);
                    dirty = true;
                    refreshPreview();
                    Toast.makeText(this, "🧼 ওয়াটারমার্ক রিমুভ সম্পন্ন!", Toast.LENGTH_SHORT).show();
                }
            });
        });
    }

    private void restorePhotoOnCurrentPage() {
        if (filteredPages.isEmpty()) {
            Toast.makeText(this, "আগে একটি ছবি বা ডকুমেন্ট নিন!", Toast.LENGTH_SHORT).show();
            return;
        }
        Toast.makeText(this, "🖼️ ছবি রিস্টোর হচ্ছে...", Toast.LENGTH_SHORT).show();
        final int idx = currentPageIdx;
        final Bitmap src = rawPages.get(idx);
        executor.execute(() -> {
            Bitmap restored = NativeImageUtils.restoreOldPhoto(src);
            runOnUiThread(() -> {
                if (idx < filteredPages.size()) {
                    rawPages.set(idx, restored);
                    filteredPages.set(idx, restored);
                    dirty = true;
                    refreshPreview();
                    Toast.makeText(this, "🖼️ ছবি রিস্টোর সম্পন্ন!", Toast.LENGTH_SHORT).show();
                }
            });
        });
    }

    private void dewarpCurrentPage() {
        if (filteredPages.isEmpty()) {
            Toast.makeText(this, "আগে একটি ডকুমেন্ট বা বইয়ের পেজ নিন!", Toast.LENGTH_SHORT).show();
            return;
        }
        Toast.makeText(this, "📐 বাঁকা পেজ ফ্ল্যাটেন হচ্ছে...", Toast.LENGTH_SHORT).show();
        final int idx = currentPageIdx;
        final Bitmap src = rawPages.get(idx);
        final Bitmap before = filteredPages.get(idx);
        executor.execute(() -> {
            Bitmap flattened = NativeImageUtils.dewarpCurvedDocument(src);
            runOnUiThread(() -> {
                if (isFinishing() || isDestroyed() || idx >= rawPages.size()
                        || rawPages.get(idx) != src || filteredPages.get(idx) != before) return;
                if (flattened == null || flattened == src) {
                    Toast.makeText(this, "নির্ভরযোগ্যভাবে বাঁক ঠিক করা যায়নি। পৃষ্ঠা বদলায়নি।",
                            Toast.LENGTH_SHORT).show();
                    return;
                }
                {
                    rawPages.set(idx, flattened);
                    filteredPages.set(idx, flattened);
                    dirty = true;
                    refreshPreview();
                    Toast.makeText(this, "📐 পৃষ্ঠার বাঁক আংশিক সমান করা হয়েছে।", Toast.LENGTH_SHORT).show();
                }
            });
        });
    }

    private void applyAiSuperFilterOnCurrentPage() {
        if (filteredPages.isEmpty()) {
            Toast.makeText(this, "আগে একটি ডকুমেন্ট ছবি নিন!", Toast.LENGTH_SHORT).show();
            return;
        }
        Toast.makeText(this, "🌟 AI সুপার ফিল্টার প্রয়োগ হচ্ছে...", Toast.LENGTH_SHORT).show();
        final int idx = currentPageIdx;
        final Bitmap src = rawPages.get(idx);
        executor.execute(() -> {
            Bitmap enhanced = NativeImageUtils.applyAiSuperFilter(src);
            runOnUiThread(() -> {
                if (idx < filteredPages.size()) {
                    rawPages.set(idx, enhanced);
                    filteredPages.set(idx, enhanced);
                    dirty = true;
                    refreshPreview();
                    Toast.makeText(this, "🌟 AI সুপার ফিল্টার সম্পন্ন — ছায়া ও ভাঁজ দূর হয়েছে!", Toast.LENGTH_SHORT).show();
                }
            });
        });
    }

    private void runImportAutoAction(String action) {
        if (action == null || action.isEmpty() || filteredPages.isEmpty()) return;
        if ("erase_hw".equals(action)) {
            eraseHandwritingOnCurrentPage();
        } else if ("moire".equals(action)) {
            removeMoireOnCurrentPage();
        } else if ("hd_restore".equals(action)) {
            hdRestoreCurrentPage();
        } else if ("remove_watermark".equals(action)) {
            removeWatermarkOnCurrentPage();
        } else if ("restore_photo".equals(action)) {
            restorePhotoOnCurrentPage();
        } else if ("dewarp".equals(action)) {
            dewarpCurrentPage();
        } else if ("ai_super".equals(action)) {
            applyAiSuperFilterOnCurrentPage();
        }
    }

    private void importPdfUri(Uri uri) {
        OrderedScanImport.Ticket ticket = beginImport(1, "PDF পেজ পড়া হচ্ছে…");
        pendingAutoAction = null;
        importWorker = executor.submit(() -> {
            if (!scanImports.isCurrent(ticket)) return;
            List<Bitmap> rendered = NativePdfUtils.renderPdfPagesFromUri(this, uri);
            if (!scanImports.isCurrent(ticket)) return;
            runOnUiThread(() -> {
                if (!canAcceptImport(ticket)) return;
                List<ImportedPage> pages = new ArrayList<>();
                for (Bitmap b : rendered) {
                    if (b != null) pages.add(new ImportedPage(b, b, b, null));
                }
                if (scanImports.accept(ticket, 0, pages.size()) == null) return;
                appendImportedPages(pages);
                finishImport(ticket);
                String info = pages.isEmpty() ? "PDF পড়া যায়নি"
                        : pages.size() + "টি PDF পেজ যুক্ত হয়েছে";
                // PdfRenderer returns at most the first 30 pages; don't imply whole-file import.
                if (pages.size() == 30) info += " · প্রথম ৩০ পেজ পর্যন্ত";
                Toast.makeText(this, info, Toast.LENGTH_LONG).show();
            });
        });
    }

    private void checkCameraAndLaunch() {
        if (ContextCompat.checkSelfPermission(this, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) {
            launchNativeCamera(preferredScanMode);
        } else {
            cameraPermLauncher.launch(Manifest.permission.CAMERA);
        }
    }

    private void launchNativeCamera(String mode) {
        Intent intent = new Intent(this, InAppCameraActivity.class);
        intent.putExtra(InAppCameraActivity.EXTRA_SCAN_MODE, mode);
        cameraLauncher.launch(intent);
    }

    private void loadBatchUriPages(List<String> uriStrings, List<String> quadStrings, boolean bookSplit) {
        if (uriStrings.isEmpty()) return;
        // Snapshot the capture choices. Changes to editor controls cannot affect a running import.
        List<String> sources = new ArrayList<>(uriStrings);
        List<String> quads = quadStrings == null ? Collections.emptyList() : new ArrayList<>(quadStrings);
        OrderedScanImport.Ticket ticket = beginImport(sources.size(), "স্ক্যান পেজ পড়া হচ্ছে…");
        String autoAction = pendingAutoAction;
        pendingAutoAction = null;
        ImageImport job = new ImageImport(ticket, sources, quads, bookSplit, autoCropPref,
                currentFilterMode, currentBrightness, currentContrast, autoAction);
        enqueueImportSource(job, 0);
    }

    private void loadUriPage(Uri uri, PointF[] hintQuad, boolean bookSplit) {
        loadBatchUriPages(Collections.singletonList(uri.toString()),
                Collections.singletonList(NativeImageUtils.serializeQuad(hintQuad)), bookSplit);
    }

    private OrderedScanImport.Ticket beginImport(int inputs, String status) {
        cancelActiveImport(false);
        OrderedScanImport.Ticket ticket = scanImports.begin(inputs);
        importStatus.setText(status);
        importPanel.setVisibility(View.VISIBLE);
        return ticket;
    }

    private boolean canAcceptImport(OrderedScanImport.Ticket ticket) {
        return !isFinishing() && !isDestroyed() && scanImports.isCurrent(ticket);
    }

    private void enqueueImportSource(ImageImport job, int index) {
        // Schedule the next source only after the UI accepted this one. At most one
        // source (two pages for a spread) can be waiting for the editor to commit it.
        importWorker = executor.submit(() -> {
            if (!scanImports.isCurrent(job.ticket)) return;
            List<ImportedPage> pages;
            try {
                pages = prepareImportSource(job, index);
            } catch (RuntimeException failure) {
                pages = Collections.emptyList();
            }
            if (!scanImports.isCurrent(job.ticket)) {
                discardPreparedSource(pages);
                return;
            }
            List<ImportedPage> prepared = pages;
            runOnUiThread(() -> {
                if (!canAcceptImport(job.ticket)) {
                    discardPreparedSource(prepared);
                    return;
                }
                OrderedScanImport.Summary accepted = scanImports.accept(job.ticket, index, prepared.size());
                if (accepted == null) {
                    discardPreparedSource(prepared);
                    return;
                }
                appendImportedPages(prepared);
                if (!prepared.isEmpty() && prepared.get(0).source == null) job.originalsUnavailable++;
                importStatus.setText(accepted.processed + "/" + accepted.sources + " ইনপুট দেখা হয়েছে"
                        + (accepted.failed == 0 ? "" : " · " + accepted.failed + " ব্যর্থ"));
                if (accepted.unprocessed > 0) {
                    enqueueImportSource(job, index + 1);
                } else {
                    finishImport(job.ticket);
                    String info = accepted.pages + "টি পেজ যুক্ত হয়েছে";
                    if (accepted.failed > 0) info += " · " + accepted.failed + "টি ছবি পড়া যায়নি";
                    if (job.originalsUnavailable > 0) info += " · " + job.originalsUnavailable
                            + "টি ইনপুটের মূল ফাইল সেশনে রাখা যায়নি";
                    Toast.makeText(this, info, Toast.LENGTH_LONG).show();
                    if (accepted.pages > 0 && job.autoAction != null && !job.autoAction.isEmpty()) {
                        currentPageIdx = filteredPages.size() - 1;
                        refreshPreview();
                        runImportAutoAction(job.autoAction);
                    }
                }
            });
        });
    }

    private StagedOriginal stageSelectedOriginal(Uri uri, OrderedScanImport.Ticket ticket) {
        File staged = null;
        try (InputStream source = getContentResolver().openInputStream(uri)) {
            if (originalStagingFolder == null) originalStagingFolder = EncodedScanStaging.openSession(getCacheDir());
            staged = EncodedScanStaging.stage(originalStagingFolder, source,
                    EncodedScanStaging.MAX_SOURCE_BYTES, EncodedScanStaging.MAX_SESSION_BYTES,
                    () -> scanImports.isCurrent(ticket));
            BitmapFactory.Options probe = new BitmapFactory.Options();
            probe.inJustDecodeBounds = true;
            BitmapFactory.decodeFile(staged.getAbsolutePath(), probe);
            if (probe.outWidth <= 0 || probe.outHeight <= 0) throw new IOException("Unreadable image");
            return new StagedOriginal(staged, probe);
        } catch (IOException | RuntimeException e) {
            if (staged != null) staged.delete();
            // The original-file option is omitted if staging exceeds limits or is unavailable.
            // The edited scan can still be created from the normal URI decode path.
            return null;
        }
    }

    private static void discardPreparedSource(List<ImportedPage> prepared) {
        // At most one original is staged per input; book halves share it.
        if (!prepared.isEmpty() && prepared.get(0).source != null) prepared.get(0).source.file.delete();
    }

    private List<ImportedPage> prepareImportSource(ImageImport job, int index) {
        Uri uri = Uri.parse(job.uris.get(index));
        StagedOriginal staged = stageSelectedOriginal(uri, job.ticket);
        boolean retain = false;
        try {
            if (!scanImports.isCurrent(job.ticket)) return Collections.emptyList();
            Uri input = staged == null ? uri : Uri.fromFile(staged.file);
            Bitmap original = NativeImageUtils.loadBitmapSafe(this, input, 1600);
            if (original == null || !scanImports.isCurrent(job.ticket)) return Collections.emptyList();
            PointF[] hint = index < job.quads.size() ? NativeImageUtils.parseQuad(job.quads.get(index)) : null;
            Bitmap cropped = job.crop ? NativeImageUtils.autoPerspectiveCropDocWithHint(original, hint) : original;
            if (cropped == null || !scanImports.isCurrent(job.ticket)) return Collections.emptyList();
            Bitmap[] raw = job.bookSplit ? NativeImageUtils.splitBookPages(cropped) : new Bitmap[]{cropped};
            List<ImportedPage> result = new ArrayList<>(raw.length);
            for (Bitmap page : raw) {
                if (page == null || !scanImports.isCurrent(job.ticket)) return Collections.emptyList();
                Bitmap filtered = NativeImageUtils.applyDocFilter(page, job.filter);
                if (filtered == null) return Collections.emptyList();
                Bitmap processed = NativeImageUtils.adjustBrightnessContrast(filtered, job.brightness, job.contrast);
                if (processed == null) return Collections.emptyList();
                result.add(new ImportedPage(job.bookSplit ? page : original, page, processed, staged));
            }
            retain = !result.isEmpty();
            if (retain && staged != null) {
                staged.book = job.bookSplit;
                staged.autoCropped = cropped != original;
                staged.initialRaw = new WeakReference<>(result.get(0).raw);
                staged.initialRendered = new WeakReference<>(result.get(0).filtered);
            }
            return result;
        } finally {
            if (!retain && staged != null) staged.file.delete();
        }
    }

    private void appendImportedPages(List<ImportedPage> pages) {
        if (pages.isEmpty()) return;
        boolean empty = filteredPages.isEmpty();
        for (ImportedPage page : pages) {
            // Keep uncropped pixels available for the editor's crop action and never modify source URIs.
            uncroppedPages.add(page.original);
            rawPages.add(page.raw);
            filteredPages.add(page.filtered);
            originalSources.add(page.source);
        }
        if (empty) currentPageIdx = 0;
        dirty = true;
        // Avoid rebuilding thumbnail strips for every added page. The first and last commits
        // refresh the strip; the import status announces individual source progress meanwhile.
        if (empty) refreshPreview();
    }

    private void finishImport(OrderedScanImport.Ticket ticket) {
        OrderedScanImport.Summary completed = scanImports.finish(ticket);
        if (completed == null) return;
        importWorker = null;
        importPanel.setVisibility(View.GONE);
        if (completed.pages > 0) {
            refreshPreview();
            saveToStore(false);
        }
    }

    private void cancelActiveImport(boolean tellUser) {
        OrderedScanImport.Summary cancelled = scanImports.cancel();
        if (cancelled == null) return;
        if (importWorker != null) importWorker.cancel(false);
        importWorker = null;
        importPanel.setVisibility(View.GONE);
        // Completed pages remain in the current document; unfinished jobs cannot publish more pages.
        if (cancelled.pages > 0) {
            refreshPreview();
            saveToStore(false);
        }
        if (tellUser) {
            String info = "ইমপোর্ট থামানো হয়েছে · " + cancelled.pages + "টি পেজ রাখা হয়েছে";
            if (cancelled.failed > 0) info += " · " + cancelled.failed + "টি ইনপুট ব্যর্থ";
            if (cancelled.unprocessed > 0) info += " · " + cancelled.unprocessed + "টি ইনপুট যোগ হয়নি";
            Toast.makeText(this, info, Toast.LENGTH_LONG).show();
        }
    }

    private void openInteractiveCropDialog() {
        if (rawPages.isEmpty()) return;
        final int idx = currentPageIdx;
        final Bitmap[] workingSrc = new Bitmap[]{
                (idx < uncroppedPages.size()) ? uncroppedPages.get(idx) : rawPages.get(idx)
        };

        android.app.Dialog dialog = new android.app.Dialog(this, android.R.style.Theme_Black_NoTitleBar_Fullscreen);
        LinearLayout wrap = new LinearLayout(this);
        wrap.setOrientation(LinearLayout.VERTICAL);
        wrap.setBackgroundColor(Color.parseColor("#0B0F19"));
        wrap.setFitsSystemWindows(true);

        // Top Bar
        LinearLayout topBar = new LinearLayout(this);
        topBar.setOrientation(LinearLayout.HORIZONTAL);
        topBar.setGravity(Gravity.CENTER_VERTICAL);
        topBar.setBackgroundColor(Color.parseColor("#111827"));
        topBar.setPadding(20, 18, 20, 18);

        Button btnCancel = new Button(this);
        btnCancel.setText("✕ বাতিল");
        btnCancel.setAllCaps(false);
        btnCancel.setTextColor(Color.WHITE);
        btnCancel.setBackgroundColor(Color.TRANSPARENT);
        btnCancel.setOnClickListener(v -> dialog.dismiss());

        TextView tvCropTitle = new TextView(this);
        tvCropTitle.setText("✂️ ক্রপ করুন (" + (idx + 1) + "/" + rawPages.size() + ")");
        tvCropTitle.setTextColor(Color.WHITE);
        tvCropTitle.setTextSize(15f);
        tvCropTitle.setTypeface(null, android.graphics.Typeface.BOLD);
        tvCropTitle.setGravity(Gravity.CENTER);
        tvCropTitle.setLayoutParams(new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f));

        topBar.addView(btnCancel);
        topBar.addView(tvCropTitle);

        // Full-Screen 8-Handle CornerCropView with Magnifier Loupe
        CornerCropView cropView = new CornerCropView(this);
        cropView.setBackgroundColor(Color.parseColor("#0B0F19"));
        cropView.setLayoutParams(new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, 0, 1f));
        PointF[] detected = NativeImageUtils.detectDocumentQuadLive(workingSrc[0]);
        cropView.setImageAndCorners(workingSrc[0], detected);

        // Interactive Crop Bottom Action Bar: Rotate Left | Rotate Right | Full/Auto | Next ->
        LinearLayout bar = new LinearLayout(this);
        bar.setOrientation(LinearLayout.HORIZONTAL);
        bar.setGravity(Gravity.CENTER_VERTICAL);
        bar.setBackgroundColor(Color.parseColor("#111827"));
        bar.setPadding(16, 16, 16, 20);

        Button btnRotL = new Button(this);
        btnRotL.setText("↺ বামে");
        btnRotL.setAllCaps(false);
        btnRotL.setTextColor(Color.WHITE);
        btnRotL.setBackgroundColor(Color.TRANSPARENT);
        btnRotL.setLayoutParams(new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f));
        btnRotL.setOnClickListener(v -> {
            workingSrc[0] = NativeImageUtils.rotateBitmap(workingSrc[0], -90f);
            cropView.setImageAndCorners(workingSrc[0], NativeImageUtils.detectDocumentQuadLive(workingSrc[0]));
        });

        Button btnRotR = new Button(this);
        btnRotR.setText("↻ ডানে");
        btnRotR.setAllCaps(false);
        btnRotR.setTextColor(Color.WHITE);
        btnRotR.setBackgroundColor(Color.TRANSPARENT);
        btnRotR.setLayoutParams(new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f));
        btnRotR.setOnClickListener(v -> {
            workingSrc[0] = NativeImageUtils.rotateBitmap(workingSrc[0], 90f);
            cropView.setImageAndCorners(workingSrc[0], NativeImageUtils.detectDocumentQuadLive(workingSrc[0]));
        });

        Button btnFullToggle = new Button(this);
        btnFullToggle.setText("⛶ সম্পূর্ণ");
        btnFullToggle.setAllCaps(false);
        btnFullToggle.setTextColor(Color.WHITE);
        btnFullToggle.setBackgroundColor(Color.TRANSPARENT);
        btnFullToggle.setLayoutParams(new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f));
        btnFullToggle.setOnClickListener(v -> {
            if (cropView.isFullImage()) {
                cropView.restoreAutoQuad();
                btnFullToggle.setText("⛶ সম্পূর্ণ");
            } else {
                cropView.setFullImage();
                btnFullToggle.setText("✨ অটো");
            }
        });

        Button btnNext = new Button(this);
        btnNext.setText("পরবর্তী →");
        btnNext.setAllCaps(false);
        btnNext.setTextColor(Color.WHITE);
        btnNext.setBackgroundResource(R.drawable.bg_btn_primary);
        btnNext.setLayoutParams(new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1.25f));
        btnNext.setOnClickListener(v -> {
            PointF[] pts = cropView.getNormalizedCorners();
            final Bitmap finalSrc = workingSrc[0];
            dialog.dismiss();
            executor.execute(() -> {
                Bitmap warped = NativeImageUtils.perspectiveCropWithQuad(finalSrc, pts);
                Bitmap proc = processBitmap(warped);
                runOnUiThread(() -> {
                    if (idx < uncroppedPages.size()) uncroppedPages.set(idx, finalSrc);
                    rawPages.set(idx, warped);
                    filteredPages.set(idx, proc);
                    dirty = true;
                    refreshPreview();
                    saveToStore(false);
                    Toast.makeText(this, "✂️ পার্সপেক্টিভ ক্রপ ও ফিল্টার সম্পন্ন!", Toast.LENGTH_SHORT).show();
                });
            });
        });

        bar.addView(btnRotL);
        bar.addView(btnRotR);
        bar.addView(btnFullToggle);
        bar.addView(btnNext);

        wrap.addView(topBar);
        wrap.addView(cropView);
        wrap.addView(bar);

        dialog.setContentView(wrap);
        dialog.show();
    }

    private void runOcrOnCurrentPage() {
        if (filteredPages.isEmpty()) {
            Toast.makeText(this, "প্রথমে একটি ডকুমেন্ট ছবি নিন!", Toast.LENGTH_SHORT).show();
            return;
        }
        Toast.makeText(this, "🔤 অফলাইন OCR টেক্সট পড়া হচ্ছে...", Toast.LENGTH_SHORT).show();
        executor.execute(() -> {
            String txt = NativeImageUtils.extractTextOCR(filteredPages.get(currentPageIdx));
            runOnUiThread(() -> {
                String msg = txt.trim().isEmpty() ? "কোনো স্পষ্ট লেখা পাওয়া যায়নি।" : txt.trim();
                new AlertDialog.Builder(this)
                        .setTitle("🔤 OCR প্রাপ্ত লেখা")
                        .setMessage(msg)
                        .setPositiveButton("📋 কপি", (d, w) -> {
                            ClipboardManager cm = (ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE);
                            if (cm != null) {
                                cm.setPrimaryClip(ClipData.newPlainText("camlab OCR", msg));
                                Toast.makeText(this, "টেক্সট কপি করা হয়েছে!", Toast.LENGTH_SHORT).show();
                            }
                        })
                        .setNeutralButton("📝 Word / Excel", (d, w) -> {
                            String[] fmts = new String[]{"📝 MS Word (.docx)", "📊 Excel CSV (.csv)"};
                            new AlertDialog.Builder(this)
                                    .setTitle("ফরম্যাট বেছে নিন")
                                    .setItems(fmts, (d2, which) -> executor.execute(() -> {
                                        try {
                                            if (which == 0) {
                                                String docName = "camlab_Word_" + System.currentTimeMillis() + ".docx";
                                                File f = NativePdfUtils.exportToWordDocx(this, currentDocTitle, msg, docName);
                                                runOnUiThread(() -> {
                                                    Toast.makeText(this, "✅ Word সেভ হয়েছে: " + docName, Toast.LENGTH_LONG).show();
                                                    NativePdfUtils.shareFile(this, f, NativeOfficeWriter.DOCX);
                                                });
                                            } else {
                                                String xlsxName = "camlab_Excel_" + System.currentTimeMillis() + ".xlsx";
                                                File f = NativePdfUtils.exportToExcelXlsx(this, msg, xlsxName);
                                                runOnUiThread(() -> {
                                                    Toast.makeText(this, "✅ Excel XLSX সেভ হয়েছে: " + xlsxName, Toast.LENGTH_LONG).show();
                                                    NativePdfUtils.shareFile(this, f, NativeOfficeWriter.XLSX);
                                                });
                                            }
                                        } catch (Exception ignored) {}
                                    }))
                                    .show();
                        })
                        .setNegativeButton("বন্ধ", null)
                        .show();
            });
        });
    }

    private Bitmap processBitmap(Bitmap raw) {
        Bitmap filtered = NativeImageUtils.applyDocFilter(raw, currentFilterMode);
        return NativeImageUtils.adjustBrightnessContrast(filtered, currentBrightness, currentContrast);
    }

    private void setFilter(int mode) {
        currentFilterMode = mode;
        updateFilterButtonsUi();
        reapplyFilterAndAdjustToCurrent();
    }

    private void reapplyFilterAndAdjustToCurrent() {
        if (rawPages.isEmpty()) return;
        final int idx = currentPageIdx;
        final Bitmap raw = rawPages.get(idx);
        final Bitmap prior = filteredPages.get(idx);
        final int filter = currentFilterMode;
        final float brightness = currentBrightness, contrast = currentContrast;
        final int request = ++editRequestGeneration;
        setEditorBusy(true);
        executor.execute(() -> {
            Bitmap result;
            try {
                result = NativeImageUtils.adjustBrightnessContrast(
                        NativeImageUtils.applyDocFilter(raw, filter), brightness, contrast);
            } catch (RuntimeException failure) {
                runOnUiThread(() -> {
                    if (request == editRequestGeneration && !isDestroyed()) {
                        setEditorBusy(false);
                        Toast.makeText(this, "এডিট প্রয়োগ হয়নি", Toast.LENGTH_SHORT).show();
                    }
                });
                return;
            }
            runOnUiThread(() -> {
                if (isFinishing() || isDestroyed() || request != editRequestGeneration) return;
                // A moved or deleted page must not receive another page's processing result.
                if (idx < rawPages.size() && idx < filteredPages.size() && rawPages.get(idx) == raw
                        && filteredPages.get(idx) == prior && result != null) {
                    filteredPages.set(idx, result);
                    dirty = true;
                }
                if (request == editRequestGeneration) {
                    setEditorBusy(false);
                    refreshPreview();
                }
            });
        });
    }

    private void updateFilterButtonsUi() {
        for (Map.Entry<Integer, Button> e : filterButtons.entrySet()) {
            boolean active = e.getKey() == currentFilterMode;
            Button button = e.getValue();
            button.setSelected(active);
            button.setBackgroundResource(active ? R.drawable.bg_editor_filter_selected : R.drawable.bg_editor_filter_normal);
            button.setTextColor(ContextCompat.getColor(this, active ? R.color.cl_accent : R.color.cl_ink));
            button.setTypeface(null, active ? Typeface.BOLD : Typeface.NORMAL);
        }
    }

    private void setEditorBusy(boolean busy) {
        previewProgress.setVisibility(busy ? View.VISIBLE : View.GONE);
        editorStatus.setText(busy ? "এডিট প্রয়োগ হচ্ছে…" : "এডিট করতে টুল বেছে নিন");
        updatePrimaryEditAvailability(!filteredPages.isEmpty(), busy);
        findViewById(R.id.btn_doc_save_store).setEnabled(!busy && !filteredPages.isEmpty());
        findViewById(R.id.btn_doc_export).setEnabled(!busy && !filteredPages.isEmpty());
        findViewById(R.id.btn_doc_share).setEnabled(!busy && !filteredPages.isEmpty());
    }

    private void showSinglePage() {
        if (gridMode) {
            gridMode = false;
            refreshPreview();
        }
    }

    private void toggleEditorPanel(View chosen) {
        if (filteredPages.isEmpty()) return;
        showSinglePage();
        showEditorPanel(chosen.getVisibility() == View.VISIBLE ? null : chosen);
    }

    private void showEditorPanel(View chosen) {
        filterPanel.setVisibility(chosen == filterPanel ? View.VISIBLE : View.GONE);
        adjustPanel.setVisibility(chosen == adjustPanel ? View.VISIBLE : View.GONE);
        moreTools.setVisibility(chosen == moreTools ? View.VISIBLE : View.GONE);
        updatePageTrayForEditor();
        highlightEditorTool(R.id.btn_doc_filters, chosen == filterPanel);
        highlightEditorTool(R.id.btn_doc_adjust, chosen == adjustPanel);
        highlightEditorTool(R.id.btn_doc_more_tools, chosen == moreTools);
        if (chosen == filterPanel) refreshFilterPreviews();
    }

    private void updatePageTrayForEditor() {
        int heightDp = getResources().getConfiguration().screenHeightDp;
        boolean openPanel = filterPanel.getVisibility() == View.VISIBLE
                || adjustPanel.getVisibility() == View.VISIBLE || moreTools.getVisibility() == View.VISIBLE;
        // Keep all navigation available for multi-page scans. For one page,
        // close the active tool panel to bring the add/reorder tray back.
        boolean compact = heightDp > 0 && heightDp <= 520 && filteredPages.size() == 1 && !gridMode && openPanel;
        findViewById(R.id.doc_page_tray).setVisibility(compact ? View.GONE : View.VISIBLE);
        TextView caption = findViewById(R.id.tv_doc_editor_caption);
        caption.setText(compact ? "CAM LAB · এডিটর · ১/১" : "CAM LAB · এডিটর");
    }

    private void highlightEditorTool(int id, boolean active) {
        Button btn = findViewById(id);
        btn.setSelected(active);
        btn.setTextColor(ContextCompat.getColor(this, active ? R.color.cl_accent : R.color.cl_ink));
    }

    private void refreshFilterPreviews() {
        if (filterPanel.getVisibility() != View.VISIBLE || currentPageIdx >= rawPages.size()) return;
        Bitmap src = rawPages.get(currentPageIdx);
        if (src == lastFilterPreviewSource) return;
        lastFilterPreviewSource = src;
        final int generation = ++filterPreviewGeneration;
        for (Button button : filterButtons.values()) button.setCompoundDrawables(null, null, null, null);
        final List<Integer> modes = new ArrayList<>(filterButtons.keySet());
        executor.execute(() -> {
            if (generation != filterPreviewGeneration) return;
            try {
                float scale = Math.min(1f, 160f / Math.max(src.getWidth(), src.getHeight()));
                Bitmap small = Bitmap.createScaledBitmap(src, Math.max(1, Math.round(src.getWidth() * scale)),
                        Math.max(1, Math.round(src.getHeight() * scale)), true);
                Map<Integer, Bitmap> previews = new LinkedHashMap<>();
                for (int mode : modes) {
                    if (generation != filterPreviewGeneration) return;
                    previews.put(mode, NativeImageUtils.applyDocFilter(small, mode));
                }
                runOnUiThread(() -> {
                    if (generation != filterPreviewGeneration || isFinishing() || isDestroyed()) return;
                    for (Map.Entry<Integer, Bitmap> preview : previews.entrySet()) {
                        Bitmap bmp = preview.getValue();
                        if (bmp == null) continue;
                        BitmapDrawable thumb = new BitmapDrawable(getResources(), bmp);
                        float ratio = Math.min((float) editorDp(44) / bmp.getWidth(), (float) editorDp(35) / bmp.getHeight());
                        thumb.setBounds(0, 0, Math.max(1, Math.round(bmp.getWidth() * ratio)),
                                Math.max(1, Math.round(bmp.getHeight() * ratio)));
                        filterButtons.get(preview.getKey()).setCompoundDrawables(null, thumb, null, null);
                    }
                });
            } catch (RuntimeException ignored) {
                // Filters remain available via their labels even if a sample cannot be generated.
            }
        });
    }

    private int editorDp(float value) {
        return Math.round(value * getResources().getDisplayMetrics().density);
    }

    private void renderPageStrip() {
        boolean restoreKeyboardFocus = pageStrip.hasFocus();
        pageStrip.removeAllViews();
        View selected = null;
        for (int i = 0; i < filteredPages.size(); i++) {
            final int index = i;
            final boolean active = index == currentPageIdx;
            Bitmap page = filteredPages.get(i);
            Bitmap thumb = pageThumbs.get(page);
            if (thumb == null) {
                float scale = Math.min(1f, (float) editorDp(54) / Math.max(page.getWidth(), page.getHeight()));
                thumb = Bitmap.createScaledBitmap(page, Math.max(1, Math.round(page.getWidth() * scale)),
                        Math.max(1, Math.round(page.getHeight() * scale)), true);
                if (thumb != page) pageThumbs.put(page, thumb);
            }
            FrameLayout tile = new FrameLayout(this);
            LinearLayout.LayoutParams tileParams = new LinearLayout.LayoutParams(editorDp(48), editorDp(56));
            tileParams.setMarginEnd(editorDp(6));
            tile.setLayoutParams(tileParams);
            tile.setBackgroundResource(active ? R.drawable.bg_editor_page_thumbnail_selected
                    : R.drawable.bg_editor_page_thumbnail);
            tile.setPadding(editorDp(5), editorDp(4), editorDp(5), editorDp(4));
            tile.setContentDescription("পৃষ্ঠা " + (i + 1) + " / " + filteredPages.size());
            tile.setSelected(active);
            tile.setFocusable(true);

            ImageView image = new ImageView(this);
            image.setImageBitmap(thumb);
            image.setScaleType(ImageView.ScaleType.FIT_CENTER);
            image.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
            tile.addView(image, new FrameLayout.LayoutParams(-1, -1, Gravity.CENTER));

            TextView badge = new TextView(this);
            badge.setText(String.valueOf(i + 1));
            badge.setTextColor(active ? Color.WHITE : ContextCompat.getColor(this, R.color.cl_muted));
            badge.setTextSize(9);
            badge.setGravity(Gravity.CENTER);
            badge.setBackgroundResource(active ? R.drawable.bg_pill_teal : R.drawable.bg_chip);
            badge.setPadding(editorDp(4), 0, editorDp(4), 0);
            badge.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
            tile.addView(badge, new FrameLayout.LayoutParams(-2, editorDp(14), Gravity.BOTTOM | Gravity.END));
            tile.setOnClickListener(v -> {
                currentPageIdx = index;
                gridMode = false;
                refreshPreview();
            });
            pageStrip.addView(tile);
            if (active) selected = tile;
        }
        if (selected != null) {
            final View activeTile = selected;
            pageStripScroll.post(() -> {
                if (activeTile.getParent() != pageStrip) return;
                if (restoreKeyboardFocus) activeTile.requestFocus();
                int start = pageStripScroll.getScrollX(), end = start + pageStripScroll.getWidth();
                if (activeTile.getLeft() < start || activeTile.getRight() > end)
                    pageStripScroll.smoothScrollTo(Math.max(0, activeTile.getLeft() - editorDp(12)), 0);
            });
        }
    }

    private final LastPageRotation<Bitmap> rotation = new LastPageRotation<>();

    private LastPageRotation.State<Bitmap> pageRotationState(int index) {
        if (index < 0 || index >= rawPages.size() || index >= filteredPages.size()
                || index >= uncroppedPages.size()) return null;
        return new LastPageRotation.State<>(uncroppedPages.get(index), rawPages.get(index), filteredPages.get(index));
    }

    private void installRotation(int index, LastPageRotation.State<Bitmap> state) {
        uncroppedPages.set(index, state.cropSource);
        rawPages.set(index, state.scan);
        filteredPages.set(index, state.edited);
        dirty = true;
        refreshPreview();
    }

    private void replayRotation(boolean redo) {
        if (previewProgress.getVisibility() == View.VISIBLE) return;
        LastPageRotation.State<Bitmap> target = rotation.change(pageRotationState(currentPageIdx), redo);
        if (target != null) installRotation(currentPageIdx, target);
    }

    private void compareCropSource() {
        LastPageRotation.State<Bitmap> snapshot = pageRotationState(currentPageIdx);
        if (snapshot == null) return;
        ImageView image = new ImageView(this);
        image.setMinimumHeight(editorDp(280));
        image.setScaleType(ImageView.ScaleType.FIT_CENTER);
        image.setImageBitmap(snapshot.edited);
        image.setContentDescription("সম্পাদিত স্ক্যান");
        AlertDialog dialog = new AlertDialog.Builder(this).setTitle("সম্পাদিত স্ক্যান")
                .setView(image).setNegativeButton("বন্ধ করুন", null)
                .setPositiveButton("ক্রপের উৎস দেখুন", null).create();
        dialog.setOnShowListener(event -> {
            Button toggle = dialog.getButton(AlertDialog.BUTTON_POSITIVE);
            toggle.setOnClickListener(v -> {
                boolean source = image.getDrawable() instanceof BitmapDrawable
                        && ((BitmapDrawable) image.getDrawable()).getBitmap() != snapshot.cropSource;
                image.setImageBitmap(source ? snapshot.cropSource : snapshot.edited);
                String title = source ? "ক্রপের জন্য রাখা উৎস" : "সম্পাদিত স্ক্যান";
                dialog.setTitle(title);
                image.setContentDescription(title);
                toggle.setText(source ? "সম্পাদিত দেখুন" : "ক্রপের উৎস দেখুন");
            });
        });
        dialog.show();
    }

    private static long uniqueRotationBytes(LastPageRotation.State<Bitmap> before,
                                            LastPageRotation.State<Bitmap> after) {
        java.util.IdentityHashMap<Bitmap, Boolean> images = new java.util.IdentityHashMap<>();
        long size = 0;
        for (Bitmap bitmap : new Bitmap[]{before.cropSource, before.scan, before.edited,
                after.cropSource, after.scan, after.edited}) {
            if (images.put(bitmap, Boolean.TRUE) == null) size += bitmap.getAllocationByteCount();
        }
        return size;
    }

    private void rotateCurrentPage() {
        if (previewProgress.getVisibility() == View.VISIBLE) return;
        final int idx = currentPageIdx;
        final LastPageRotation.State<Bitmap> before = pageRotationState(idx);
        if (before == null) return;
        final int request = ++editRequestGeneration;
        setEditorBusy(true);
        executor.execute(() -> {
            try {
                Bitmap raw = NativeImageUtils.rotateBitmap(before.scan, 90f);
                Bitmap source = before.cropSource == before.scan ? raw
                        : NativeImageUtils.rotateBitmap(before.cropSource, 90f);
                Bitmap edited = before.edited == before.scan ? raw : before.edited == before.cropSource ? source
                        : NativeImageUtils.rotateBitmap(before.edited, 90f);
                LastPageRotation.State<Bitmap> after = new LastPageRotation.State<>(source, raw, edited);
                runOnUiThread(() -> {
                    if (isFinishing() || isDestroyed() || request != editRequestGeneration) return;
                    setEditorBusy(false);
                    if (before.matches(pageRotationState(idx))) {
                        boolean kept = rotation.record(before, after, uniqueRotationBytes(before, after));
                        installRotation(idx, after);
                        if (!kept) Toast.makeText(this, "পৃষ্ঠা ঘুরেছে, তবে এই বড় ছবিটি ফেরানোর ইতিহাসে রাখা যায়নি।",
                                Toast.LENGTH_SHORT).show();
                    } else {
                        refreshPreview();
                        Toast.makeText(this, "পৃষ্ঠা বদলেছে। আবার ঘোরান।", Toast.LENGTH_SHORT).show();
                    }
                });
            } catch (RuntimeException | OutOfMemoryError ex) {
                runOnUiThread(() -> {
                    if (isFinishing() || isDestroyed() || request != editRequestGeneration) return;
                    setEditorBusy(false);
                    refreshPreview();
                    Toast.makeText(this, "পৃষ্ঠা ঘোরানো যায়নি।", Toast.LENGTH_SHORT).show();
                });
            }
        });
    }

    private void updatePrimaryEditAvailability(boolean hasPages, boolean busy) {
        for (int id : new int[]{R.id.btn_doc_autocrop, R.id.btn_doc_rotate}) {
            View button = findViewById(id);
            button.setEnabled(hasPages && !busy);
            button.setAlpha(hasPages && !busy ? 1f : .4f);
        }
        for (int id : new int[]{R.id.btn_doc_filters, R.id.btn_doc_adjust, R.id.btn_doc_more_tools}) {
            View button = findViewById(id);
            button.setEnabled(hasPages);
            button.setAlpha(hasPages ? 1f : .4f);
        }
    }

    private void refreshPreview() {
        boolean hasPages = !filteredPages.isEmpty();
        boolean busy = previewProgress.getVisibility() == View.VISIBLE;
        LastPageRotation.State<Bitmap> selected = pageRotationState(currentPageIdx);
        findViewById(R.id.btn_doc_rotation_undo).setEnabled(!busy && rotation.canUndo(selected));
        findViewById(R.id.btn_doc_rotation_redo).setEnabled(!busy && rotation.canRedo(selected));
        findViewById(R.id.btn_doc_compare_source).setEnabled(selected != null && selected.cropSource != selected.edited);
        findViewById(R.id.btn_doc_save_store).setEnabled(hasPages && !busy);
        findViewById(R.id.btn_doc_share).setEnabled(hasPages && !busy);
        findViewById(R.id.btn_doc_export).setEnabled(hasPages && !busy);
        updatePrimaryEditAvailability(hasPages, busy);
        if (!hasPages) {
            tvCount.setText("০/০");
            tvEmpty.setVisibility(View.VISIBLE);
            ivPreview.setImageDrawable(null);
            btnPrev.setVisibility(View.GONE);
            btnNext.setVisibility(View.GONE);
            gridMode = false;
            filterPreviewGeneration++;
            lastFilterPreviewSource = null;
            viewerPanel.setVisibility(View.VISIBLE);
            gridScroll.setVisibility(View.GONE);
            btnGridToggle.setImageResource(R.drawable.ic_editor_grid);
            btnGridToggle.setEnabled(false);
            pageStrip.removeAllViews();
            showEditorPanel(null);
            return;
        }

        btnGridToggle.setEnabled(true);
        currentPageIdx = Math.max(0, Math.min(filteredPages.size() - 1, currentPageIdx));
        tvCount.setText((currentPageIdx + 1) + "/" + filteredPages.size());
        updatePageTrayForEditor();
        tvEmpty.setVisibility(View.GONE);

        viewerPanel.setVisibility(gridMode ? View.GONE : View.VISIBLE);
        gridScroll.setVisibility(gridMode ? View.VISIBLE : View.GONE);
        btnGridToggle.setImageResource(gridMode ? R.drawable.ic_editor_page : R.drawable.ic_editor_grid);
        btnGridToggle.setContentDescription(gridMode ? "একটি পৃষ্ঠা দেখুন" : "পৃষ্ঠা সাজান");
        btnPrev.setVisibility(!gridMode && currentPageIdx > 0 ? View.VISIBLE : View.GONE);
        btnNext.setVisibility(!gridMode && currentPageIdx < filteredPages.size() - 1 ? View.VISIBLE : View.GONE);
        if (gridMode) {
            renderPageGrid();
        } else {
            ivPreview.setImageBitmap(filteredPages.get(currentPageIdx));
            ivPreview.setContentDescription("পৃষ্ঠা " + (currentPageIdx + 1) + " এর স্ক্যান প্রিভিউ");
        }
        renderPageStrip();
        refreshFilterPreviews();
    }

    private void renderPageGrid() {
        gridContainer.removeAllViews();
        float density = getResources().getDisplayMetrics().density;
        int gap = Math.round(10 * density);

        LinearLayout row = null;
        for (int i = 0; i < filteredPages.size(); i++) {
            if (i % 2 == 0) {
                row = new LinearLayout(this);
                row.setOrientation(LinearLayout.HORIZONTAL);
                LinearLayout.LayoutParams rlp = new LinearLayout.LayoutParams(
                        LinearLayout.LayoutParams.MATCH_PARENT,
                        LinearLayout.LayoutParams.WRAP_CONTENT
                );
                rlp.bottomMargin = gap;
                row.setLayoutParams(rlp);
                gridContainer.addView(row);
            }
            final int pageIndex = i;
            LinearLayout card = new LinearLayout(this);
            card.setOrientation(LinearLayout.VERTICAL);
            card.setBackgroundResource(R.drawable.bg_card);
            card.setPadding(Math.round(8 * density), Math.round(8 * density), Math.round(8 * density), Math.round(8 * density));
            LinearLayout.LayoutParams clp = new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f);
            if (i % 2 == 0) clp.rightMargin = gap / 2;
            else clp.leftMargin = gap / 2;
            card.setLayoutParams(clp);

            FrameLayout imgWrap = new FrameLayout(this);
            imgWrap.setLayoutParams(new LinearLayout.LayoutParams(
                    LinearLayout.LayoutParams.MATCH_PARENT,
                    Math.round(170 * density)
            ));

            ImageView thumb = new ImageView(this);
            thumb.setLayoutParams(new FrameLayout.LayoutParams(
                    FrameLayout.LayoutParams.MATCH_PARENT,
                    FrameLayout.LayoutParams.MATCH_PARENT
            ));
            thumb.setScaleType(ImageView.ScaleType.FIT_CENTER);
            thumb.setImageBitmap(filteredPages.get(pageIndex));
            imgWrap.addView(thumb);

            TextView badge = new TextView(this);
            badge.setText(String.valueOf(pageIndex + 1));
            badge.setTextColor(Color.WHITE);
            badge.setTextSize(11f);
            badge.setTypeface(null, Typeface.BOLD);
            badge.setBackgroundResource(R.drawable.bg_pill_teal);
            badge.setPadding(Math.round(8 * density), Math.round(2 * density), Math.round(8 * density), Math.round(2 * density));
            FrameLayout.LayoutParams blp = new FrameLayout.LayoutParams(
                    FrameLayout.LayoutParams.WRAP_CONTENT,
                    FrameLayout.LayoutParams.WRAP_CONTENT
            );
            blp.gravity = Gravity.TOP | Gravity.START;
            badge.setLayoutParams(blp);
            imgWrap.addView(badge);

            card.addView(imgWrap);

            // Reorder & Delete mini controls
            LinearLayout ctrl = new LinearLayout(this);
            ctrl.setOrientation(LinearLayout.HORIZONTAL);
            ctrl.setGravity(Gravity.CENTER);
            ctrl.setPadding(0, Math.round(6 * density), 0, 0);

            TextView btnLeft = makeMiniChip("◀");
            btnLeft.setEnabled(pageIndex > 0);
            btnLeft.setAlpha(pageIndex > 0 ? 1f : 0.35f);
            btnLeft.setOnClickListener(v -> movePage(pageIndex, pageIndex - 1));

            TextView btnRight = makeMiniChip("▶");
            btnRight.setEnabled(pageIndex < filteredPages.size() - 1);
            btnRight.setAlpha(pageIndex < filteredPages.size() - 1 ? 1f : 0.35f);
            btnRight.setOnClickListener(v -> movePage(pageIndex, pageIndex + 1));

            TextView btnDel = makeMiniChip("🗑️");
            btnDel.setOnClickListener(v -> {
                currentPageIdx = pageIndex;
                deleteCurrentPage();
            });

            ctrl.addView(btnLeft);
            ctrl.addView(btnRight);
            ctrl.addView(btnDel);
            card.addView(ctrl);

            card.setOnClickListener(v -> {
                currentPageIdx = pageIndex;
                gridMode = false;
                refreshPreview();
            });

            if (row != null) row.addView(card);
        }

        if (filteredPages.size() % 2 == 1 && row != null) {
            View spacer = new View(this);
            spacer.setLayoutParams(new LinearLayout.LayoutParams(0, 1, 1f));
            row.addView(spacer);
        }
    }

    private TextView makeMiniChip(String text) {
        float density = getResources().getDisplayMetrics().density;
        TextView tv = new TextView(this);
        tv.setText(text);
        tv.setTextSize(12f);
        tv.setTextColor(Color.parseColor("#0F172A"));
        tv.setBackgroundResource(R.drawable.bg_btn_outline);
        tv.setGravity(Gravity.CENTER);
        tv.setPadding(Math.round(10 * density), Math.round(4 * density), Math.round(10 * density), Math.round(4 * density));
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT,
                LinearLayout.LayoutParams.WRAP_CONTENT
        );
        lp.leftMargin = Math.round(4 * density);
        lp.rightMargin = Math.round(4 * density);
        tv.setLayoutParams(lp);
        return tv;
    }

    private void movePage(int from, int to) {
        if (from < 0 || to < 0 || from >= filteredPages.size() || to >= filteredPages.size()) return;
        swapList(filteredPages, from, to);
        swapList(rawPages, from, to);
        swapList(originalSources, from, to);
        if (from < uncroppedPages.size() && to < uncroppedPages.size()) {
            swapList(uncroppedPages, from, to);
        }
        currentPageIdx = to;
        dirty = true;
        refreshPreview();
    }

    private <T> void swapList(List<T> list, int a, int b) {
        T tmp = list.get(a);
        list.set(a, list.get(b));
        list.set(b, tmp);
    }

    private void saveCurrentPdf() {
        if (filteredPages.isEmpty()) return;
        saveToStore(false);
        SharedPreferences prefs = getSharedPreferences("camlab_prefs", MODE_PRIVATE);
        String pdfSize = prefs.getString("pdf_size", "A4");
        float mmW = "Letter".equals(pdfSize) ? 215.9f : 210f;
        float mmH = "Letter".equals(pdfSize) ? 279.4f : 297f;
        final String safeTitle = currentDocTitle.replaceAll("[^a-zA-Z0-9_\\-]", "_");
        final String name = (safeTitle.isEmpty() ? "camlab_Doc" : safeTitle) + "_" + System.currentTimeMillis() + ".pdf";
        executor.execute(() -> {
            try {
                File saved = NativePdfUtils.saveBitmapsToPdf(this, new ArrayList<>(filteredPages), name, mmW, mmH);
                runOnUiThread(() -> {
                    Toast.makeText(this, "✅ PDF সংরক্ষিত হয়েছে: Downloads/camlab/" + name, Toast.LENGTH_LONG).show();
                    if (saved != null) NativePdfUtils.shareFile(this, saved, "application/pdf");
                });
            } catch (Exception e) {
                runOnUiThread(() -> Toast.makeText(this, "ত্রুটি: " + e.getMessage(), Toast.LENGTH_SHORT).show());
            }
        });
    }

    private boolean wordExportRunning;

    private void confirmStructuredWord() {
        if (wordExportRunning || filteredPages.isEmpty()) return;
        if (filteredPages.size() > 50) {
            Toast.makeText(this, "একটি Word ফাইলে সর্বোচ্চ ৫০ পৃষ্ঠা রপ্তানি করা যায়।",
                    Toast.LENGTH_LONG).show();
            return;
        }
        new AlertDialog.Builder(this)
                .setTitle("সব পৃষ্ঠা Word-এ রপ্তানি")
                .setMessage("বাংলা ও ইংরেজি লেখা অফলাইনে শনাক্ত করে সম্পাদনাযোগ্য লাইন ও অনুচ্ছেদ তৈরি হবে। "
                        + "প্রতিটি স্ক্যান পৃষ্ঠা নতুন Word পৃষ্ঠা থেকে শুরু হবে। আসল ছবি, টেবিল, কলাম বা পৃষ্ঠার নকশা কপি হবে না।")
                .setNegativeButton("বাতিল", null)
                .setPositiveButton("রপ্তানি", (dialog, which) -> exportStructuredWord())
                .show();
    }

    private void exportStructuredWord() {
        if (wordExportRunning || filteredPages.isEmpty() || filteredPages.size() > 50) return;
        final List<Bitmap> pages = new ArrayList<>(filteredPages);
        boolean letter = "Letter".equals(getSharedPreferences("camlab_prefs", MODE_PRIVATE)
                .getString("pdf_size", "A4"));
        wordExportRunning = true;
        Toast.makeText(this, "অফলাইনে পৃষ্ঠাগুলোর লেখা পড়া হচ্ছে…", Toast.LENGTH_SHORT).show();
        executor.execute(() -> {
            try {
                String name = "camlab_editable_" + System.currentTimeMillis() + ".docx";
                NativePdfUtils.ScanWordExport result = NativePdfUtils.exportScanWordDocx(
                        getApplicationContext(), pages, name, letter);
                runOnUiThread(() -> {
                    wordExportRunning = false;
                    if (isFinishing() || isDestroyed()) return;
                    if (result.blankPages == 0) {
                        NativePdfUtils.shareFile(this, result.file, NativeOfficeWriter.DOCX);
                    } else {
                        new AlertDialog.Builder(this).setTitle("Word ফাইল তৈরি হয়েছে")
                                .setMessage(result.blankPages + " পৃষ্ঠায় লেখা শনাক্ত হয়নি। ফাইলে সেগুলো খালি রাখা হয়েছে।")
                                .setNegativeButton("বন্ধ", null)
                                .setPositiveButton("শেয়ার", (dialog, which) ->
                                        NativePdfUtils.shareFile(this, result.file, NativeOfficeWriter.DOCX))
                                .show();
                    }
                });
            } catch (Exception | OutOfMemoryError ex) {
                runOnUiThread(() -> {
                    wordExportRunning = false;
                    if (isFinishing() || isDestroyed()) return;
                    String reason = ex instanceof OutOfMemoryError ? "এই ডিভাইসে পর্যাপ্ত মেমরি নেই" : ex.getMessage();
                    Toast.makeText(this, "Word রপ্তানি হয়নি: " + reason, Toast.LENGTH_LONG).show();
                });
            }
        });
    }

    private void saveSearchablePdf() {
        if (filteredPages.isEmpty()) return;
        saveToStore(false);
        final List<Bitmap> pages = new ArrayList<>(filteredPages);
        SharedPreferences prefs = getSharedPreferences("camlab_prefs", MODE_PRIVATE);
        boolean letter = "Letter".equals(prefs.getString("pdf_size", "A4"));
        String quality = prefs.getString("pdf_quality", "উচ্চ");
        int jpgQuality = "কম".equals(quality) ? 70 : "মাঝারি".equals(quality) ? 85 : 95;
        final String name = "camlab_searchable_" + System.currentTimeMillis() + ".pdf";
        Toast.makeText(this, "অফলাইনে স্ক্যানের লেখা পড়া হচ্ছে…", Toast.LENGTH_SHORT).show();
        executor.execute(() -> {
            try {
                File saved = NativePdfUtils.saveSearchableScanPdf(this, pages, name,
                        letter ? 215.9f : 210f, letter ? 279.4f : 297f, jpgQuality);
                runOnUiThread(() -> {
                    if (isFinishing() || isDestroyed()) return;
                    Toast.makeText(this, "সার্চযোগ্য PDF তৈরি হয়েছে", Toast.LENGTH_SHORT).show();
                    NativePdfUtils.shareFile(this, saved, "application/pdf");
                });
            } catch (Exception ex) {
                runOnUiThread(() -> {
                    if (isFinishing() || isDestroyed()) return;
                    Toast.makeText(this, "সার্চযোগ্য PDF তৈরি হয়নি: " + ex.getMessage(),
                            Toast.LENGTH_LONG).show();
                });
            }
        });
    }

    private void saveCurrentJpg() {
        if (filteredPages.isEmpty()) return;
        final Bitmap bmp = filteredPages.get(currentPageIdx);
        final String name = DocumentStore.getDocNamePrefix(this) + "Page_" + System.currentTimeMillis() + ".jpg";
        executor.execute(() -> {
            try {
                File saved = NativePdfUtils.saveBitmapImage(this, bmp, name, Bitmap.CompressFormat.JPEG);
                runOnUiThread(() -> {
                    Toast.makeText(this, "✅ JPG সেভ হয়েছে: Downloads/camlab/" + name, Toast.LENGTH_LONG).show();
                    if (saved != null) NativePdfUtils.shareFile(this, saved, "image/jpeg");
                });
            } catch (Exception e) {
                runOnUiThread(() -> Toast.makeText(this, "ত্রুটি: " + e.getMessage(), Toast.LENGTH_SHORT).show());
            }
        });
    }

    private void saveLongImage() {
        if (filteredPages.isEmpty()) return;
        executor.execute(() -> {
            try {
                String name = DocumentStore.getDocNamePrefix(this) + "LongImage_" + System.currentTimeMillis() + ".jpg";
                File saved = NativePdfUtils.exportLongImage(this, new ArrayList<>(filteredPages), name);
                runOnUiThread(() -> {
                    Toast.makeText(this, "✅ লং ইমেজ সেভ হয়েছে: Downloads/camlab/" + name, Toast.LENGTH_LONG).show();
                    if (saved != null) NativePdfUtils.shareFile(this, saved, "image/jpeg");
                });
            } catch (Exception e) {
                runOnUiThread(() -> Toast.makeText(this, "ত্রুটি: " + e.getMessage(), Toast.LENGTH_SHORT).show());
            }
        });
    }

    private void printCurrentPage() {
        if (filteredPages.isEmpty()) {
            Toast.makeText(this, "প্রথমে একটি ডকুমেন্ট ছবি নিন!", Toast.LENGTH_SHORT).show();
            return;
        }
        NativePdfUtils.printBitmap(this, filteredPages.get(currentPageIdx), "camlab_Document", true);
    }

    @Override
    protected void onDestroy() {
        // Invalidate without publishing UI or writing to storage while tearing down the editor.
        hdClosed = true;
        scanImports.cancel();
        if (importWorker != null) importWorker.cancel(false);
        executor.execute(() -> EncodedScanStaging.closeSession(originalStagingFolder));
        executor.shutdown();
        super.onDestroy();
    }
}
