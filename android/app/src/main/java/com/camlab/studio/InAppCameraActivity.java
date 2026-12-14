package com.camlab.studio;

import android.Manifest;
import android.content.ActivityNotFoundException;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.graphics.Bitmap;
import android.graphics.Color;
import android.graphics.PointF;
import android.graphics.Typeface;
import android.net.Uri;
import android.os.Bundle;
import android.os.SystemClock;
import android.provider.Settings;
import android.view.Gravity;
import android.view.View;
import android.widget.Button;
import android.widget.FrameLayout;
import android.widget.HorizontalScrollView;
import android.widget.TextView;
import android.widget.Toast;

import androidx.activity.result.ActivityResultLauncher;
import androidx.activity.result.contract.ActivityResultContracts;
import androidx.annotation.NonNull;
import androidx.appcompat.app.AppCompatActivity;
import androidx.camera.core.CameraSelector;
import androidx.camera.core.ImageAnalysis;
import androidx.camera.core.ImageCapture;
import androidx.camera.core.ImageCaptureException;
import androidx.camera.core.Preview;
import androidx.camera.core.UseCase;
import androidx.camera.lifecycle.ProcessCameraProvider;
import androidx.camera.view.PreviewView;
import androidx.core.content.ContextCompat;
import androidx.core.content.FileProvider;

import com.google.common.util.concurrent.ListenableFuture;

import java.io.File;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.Map;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/**
 * Native In-App CameraX Scanner inside camlab.
 * 10-mode carousel, Single/Batch toggle, live OpenCV quad detection, auto-capture, and gallery import.
 */
public class InAppCameraActivity extends AppCompatActivity {

    // The old setting was cosmetic and defaulted on; require opt-in for the active shutter.
    static final String PREF_AUTO_CAPTURE = "auto_capture_enabled";
    private static final String PREF_CAMERA_REQUESTED = "scanner_camera_permission_requested";
    private static final String STATE_PERMISSION_PENDING = "scanner_permission_pending";
    private enum CameraStage { WAITING, PERMISSION_RETRY, SETTINGS, NO_CAMERA, STARTING, FAILED, READY }
    public static final String EXTRA_SCAN_MODE = "scan_mode";
    public static final String EXTRA_BATCH_URIS = "batch_uris";
    public static final String EXTRA_BATCH_QUADS = "batch_quads";
    public static final String EXTRA_SINGLE_QUAD = "single_quad";

    private PreviewView viewFinder;
    private LiveQuadOverlayView liveQuadOverlay;
    private View viewScanGuide;
    private TextView tvHint;
    private Button btnFlash;
    private Button btnSwitch;
    private Button btnAutoSelect;
    private Button btnShutter;
    private Button btnDone;
    private Button btnGallery;
    private Button btnRecovery, btnGrid;
    private TextView btnToggleSingle;
    private TextView btnToggleBatch;
    private View layoutBatchToggle;
    private HorizontalScrollView hsvCamModes;

    private final Map<String, TextView> modeViews = new LinkedHashMap<>();
    private final Map<String, String> modeLabels = new LinkedHashMap<>();
    private final ArrayList<String> capturedUris = new ArrayList<>();
    private final ArrayList<String> capturedQuads = new ArrayList<>();
    private volatile long captureCooldownUntil = 0L;

    private ImageCapture imageCapture;
    private ProcessCameraProvider cameraProvider;
    private UseCase[] ownedUseCases = new UseCase[0];
    private CameraStage cameraStage = CameraStage.WAITING;
    private volatile boolean cameraReady;
    private volatile int bindingGeneration;
    private boolean permissionPending;
    private boolean hasBothLenses;
    private SharedPreferences cameraPrefs;
    private androidx.camera.core.Camera boundCamera;
    private int lensFacing = CameraSelector.LENS_FACING_BACK;
    private int flashMode = ImageCapture.FLASH_MODE_AUTO;
    private volatile String scanMode = "doc";
    private boolean batchEnabled = true; // Continuous one-by-one scanning by default

    private final AutoCaptureGate autoCaptureGate = new AutoCaptureGate();
    private volatile boolean cameraResumed;
    private volatile int captureSession;
    private boolean autoCaptureEnabled;
    private boolean galleryOpen;
    private volatile boolean isCapturing = false;
    private volatile boolean previewAnalyzeBusy = false;
    private volatile long lastImageAnalysisMs = 0L;
    private long lastAnalysisMs = 0L;
    private volatile PointF[] prevQuad = null;
    private volatile int steadyCount = 0;
    private int missedFrames = 0;
    private final ExecutorService analysisExecutor = Executors.newSingleThreadExecutor();
    private final android.os.Handler previewPollHandler = new android.os.Handler(android.os.Looper.getMainLooper());
    private Runnable previewPollTask;

    private ActivityResultLauncher<String> permLauncher;
    private ActivityResultLauncher<String> galleryLauncher;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        NativeImageUtils.ensureOpenCV();
        AiDocumentDetector.warmUpAsync(this);
        setContentView(R.layout.activity_in_app_camera);

        SharedPreferences prefs = getSharedPreferences("camlab_prefs", MODE_PRIVATE);
        autoCaptureEnabled = prefs.getBoolean(PREF_AUTO_CAPTURE, false);
        cameraPrefs = prefs;
        if (savedInstanceState != null) {
            permissionPending = savedInstanceState.getBoolean(STATE_PERMISSION_PENDING, false);
        }

        viewFinder = findViewById(R.id.view_finder);
        // TextureView allows a local preview-bitmap fallback if the analysis stream cannot bind.
        viewFinder.setImplementationMode(PreviewView.ImplementationMode.COMPATIBLE);
        liveQuadOverlay = findViewById(R.id.live_quad_overlay);
        viewScanGuide = findViewById(R.id.view_scan_guide);
        tvHint = findViewById(R.id.tv_cam_hint);
        btnFlash = findViewById(R.id.btn_cam_flash);
        btnSwitch = findViewById(R.id.btn_cam_switch);
        btnAutoSelect = findViewById(R.id.btn_cam_autoselect);
        btnShutter = findViewById(R.id.btn_cam_shutter);
        btnDone = findViewById(R.id.btn_cam_done);
        btnGallery = findViewById(R.id.btn_cam_gallery);
        btnRecovery = findViewById(R.id.btn_cam_recovery);
        btnGrid = findViewById(R.id.btn_cam_grid);
        btnToggleSingle = findViewById(R.id.btn_toggle_single);
        btnToggleBatch = findViewById(R.id.btn_toggle_batch);
        layoutBatchToggle = findViewById(R.id.layout_batch_toggle);
        hsvCamModes = findViewById(R.id.hsv_cam_modes);

        registerModeTab("ocr", R.id.btn_mode_ocr, "টেক্সট বের করুন");
        registerModeTab("id_front", R.id.btn_mode_id, "আইডি কার্ড");
        registerModeTab("doc", R.id.btn_mode_doc, "স্মার্ট স্ক্যান");
        registerModeTab("book", R.id.btn_mode_book, "বই");
        registerModeTab("passport", R.id.btn_mode_passport, "আইডি ফটো");
        registerModeTab("whiteboard", R.id.btn_mode_board, "হোয়াইটবোর্ড");
        registerModeTab("qr", R.id.btn_mode_qr, "QR কোড");
        registerModeTab("excel", R.id.btn_mode_excel, "Excel");
        registerModeTab("word", R.id.btn_mode_word, "Word");
        registerModeTab("count", R.id.btn_mode_count, "কাউন্ট");

        String modeExtra = getIntent().getStringExtra(EXTRA_SCAN_MODE);
        if (modeExtra != null && !modeExtra.isEmpty()) {
            scanMode = modeExtra;
        }

        galleryLauncher = registerForActivityResult(new ActivityResultContracts.GetContent(), uri -> {
            galleryOpen = false;
            invalidateAutoCaptureFrames();
            if (uri == null) return;
            if (batchEnabled && supportsBatchForMode(scanMode)) {
                capturedUris.add(uri.toString());
                capturedQuads.add("");
                updateBatchUi();
                if (!cameraReady) tvHint.setText("ছবি যুক্ত হয়েছে — আরও নিন বা সম্পন্ন চাপুন");
                Toast.makeText(this, "✅ পেজ " + capturedUris.size() + " যুক্ত হয়েছে!", Toast.LENGTH_SHORT).show();
            } else {
                Intent data = new Intent();
                data.setData(uri);
                data.putExtra(EXTRA_SCAN_MODE, scanMode);
                data.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
                setResult(RESULT_OK, data);
                finish();
            }
        });

        btnDone.setOnClickListener(v -> finishBatchReturn());
        btnGallery.setOnClickListener(v -> {
            if (isCapturing || galleryOpen) return;
            galleryOpen = true;
            invalidateAutoCaptureFrames();
            try {
                galleryLauncher.launch("image/*");
            } catch (ActivityNotFoundException e) {
                galleryOpen = false;
                Toast.makeText(this, "ছবি বাছার অ্যাপ পাওয়া যায়নি", Toast.LENGTH_SHORT).show();
            }
        });

        btnToggleSingle.setOnClickListener(v -> {
            if (isCapturing) return;
            batchEnabled = false;
            updateBatchToggleUi();
        });
        btnToggleBatch.setOnClickListener(v -> {
            if (isCapturing) return;
            batchEnabled = true;
            updateBatchToggleUi();
        });

        findViewById(R.id.btn_cam_close).setOnClickListener(v -> {
            setResult(RESULT_CANCELED);
            finish();
        });

        btnFlash.setOnClickListener(v -> cycleFlashMode());
        btnSwitch.setOnClickListener(v -> toggleCameraLens());
        btnShutter.setOnClickListener(v -> capturePhoto());

        updateAutoButtonUi();
        btnAutoSelect.setOnClickListener(v -> {
            if (!supportsBatchForMode(scanMode) || isCapturing) return;
            autoCaptureEnabled = !autoCaptureEnabled;
            prefs.edit().putBoolean(PREF_AUTO_CAPTURE, autoCaptureEnabled).apply();
            invalidateAutoCaptureFrames();
            updateAutoButtonUi();
        });

        btnRecovery.setOnClickListener(v -> recoverCamera());
        btnGrid.setOnClickListener(v -> {
            boolean next = !liveQuadOverlay.isShowGrid();
            liveQuadOverlay.setShowGrid(next);
            viewScanGuide.setVisibility(next ? View.VISIBLE : View.INVISIBLE);
            Toast.makeText(this, next ? "গ্রিড চালু" : "গ্রিড বন্ধ", Toast.LENGTH_SHORT).show();
        });

        configureGuideForMode(scanMode);
        updateModeTabsUi();
        updateBatchToggleUi();

        permLauncher = registerForActivityResult(new ActivityResultContracts.RequestPermission(), granted -> {
            permissionPending = false;
            evaluateCameraAccess(false);
        });
        renderCameraStage();
    }

    private boolean canAccessCamera() {
        return ContextCompat.checkSelfPermission(this, Manifest.permission.CAMERA)
                == PackageManager.PERMISSION_GRANTED;
    }

    private void evaluateCameraAccess(boolean userInitiated) {
        if (isFinishing() || isDestroyed()) return;
        boolean hasCamera = getPackageManager().hasSystemFeature(PackageManager.FEATURE_CAMERA_ANY);
        boolean granted = canAccessCamera();
        if (!granted && (cameraReady || cameraStage == CameraStage.STARTING)) stopOwnedCamera();
        CameraAvailabilityPolicy.Action action = CameraAvailabilityPolicy.action(
                hasCamera, granted, permissionPending,
                cameraPrefs.getBoolean(PREF_CAMERA_REQUESTED, false),
                shouldShowRequestPermissionRationale(Manifest.permission.CAMERA), userInitiated);
        switch (action) {
            case NO_CAMERA:
                setCameraStage(CameraStage.NO_CAMERA);
                break;
            case BIND:
                if (cameraStage != CameraStage.READY && cameraStage != CameraStage.STARTING
                        && (userInitiated || (cameraStage != CameraStage.FAILED
                        && cameraStage != CameraStage.NO_CAMERA))) startCamera();
                break;
            case WAIT:
                setCameraStage(CameraStage.WAITING);
                break;
            case REQUEST_PERMISSION:
                permissionPending = true;
                cameraPrefs.edit().putBoolean(PREF_CAMERA_REQUESTED, true).apply();
                setCameraStage(CameraStage.WAITING);
                permLauncher.launch(Manifest.permission.CAMERA);
                break;
            case SHOW_PERMISSION_RETRY:
                setCameraStage(CameraStage.PERMISSION_RETRY);
                break;
            case SHOW_SETTINGS:
                setCameraStage(CameraStage.SETTINGS);
                break;
        }
    }

    private void recoverCamera() {
        if (cameraStage == CameraStage.SETTINGS && !canAccessCamera()) {
            try {
                startActivity(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                        Uri.fromParts("package", getPackageName(), null)));
            } catch (ActivityNotFoundException e) {
                Toast.makeText(this, "সেটিংসে Cam Lab-এর ক্যামেরার অনুমতি দিন", Toast.LENGTH_LONG).show();
            }
        } else {
            evaluateCameraAccess(true);
        }
    }

    private void setCameraStage(CameraStage stage) {
        cameraStage = stage;
        cameraReady = stage == CameraStage.READY;
        renderCameraStage();
    }

    private void renderCameraStage() {
        setCameraControlsEnabled();
        btnRecovery.setVisibility(View.GONE);
        viewScanGuide.setVisibility(cameraReady && liveQuadOverlay.isShowGrid() ? View.VISIBLE : View.INVISIBLE);
        switch (cameraStage) {
            case READY: configureGuideForMode(scanMode); break;
            case WAITING: tvHint.setText("ক্যামেরার অনুমতির অপেক্ষায় · গ্যালারি ব্যবহার করা যাবে"); break;
            case STARTING: tvHint.setText("ক্যামেরা চালু হচ্ছে…"); break;
            case NO_CAMERA: tvHint.setText("ক্যামেরা পাওয়া যায়নি · গ্যালারি থেকে ছবি নিন"); break;
            case PERMISSION_RETRY:
                tvHint.setText("ক্যামেরার অনুমতি নেই · গ্যালারি ব্যবহার করা যাবে");
                showRecovery("অনুমতি দিন");
                break;
            case SETTINGS:
                tvHint.setText("সেটিংসে ক্যামেরার অনুমতি দিন অথবা গ্যালারি ব্যবহার করুন");
                showRecovery("সেটিংস খুলুন");
                break;
            case FAILED:
                tvHint.setText("ক্যামেরা চালু হয়নি · আবার চেষ্টা করুন বা গ্যালারি ব্যবহার করুন");
                showRecovery("আবার চেষ্টা");
                break;
        }
    }

    private void showRecovery(String label) {
        btnRecovery.setText(label);
        btnRecovery.setVisibility(View.VISIBLE);
    }

    private void setCameraControlsEnabled() {
        boolean active = cameraReady && !isCapturing;
        btnShutter.setEnabled(active);
        btnShutter.setAlpha(active ? 1f : .5f);
        btnSwitch.setEnabled(active && hasBothLenses);
        btnFlash.setEnabled(active && boundCamera != null && boundCamera.getCameraInfo().hasFlashUnit());
        btnGrid.setEnabled(active);
        btnAutoSelect.setEnabled(active);
    }

    private void registerModeTab(String modeKey, int viewId, String label) {
        TextView tv = findViewById(viewId);
        modeViews.put(modeKey, tv);
        modeLabels.put(modeKey, label);
        tv.setPadding(dp(10), 0, dp(10), 0);
        tv.setGravity(android.view.Gravity.CENTER);
        tv.setMinHeight(dp(44));
        tv.setFocusable(true);
        tv.setOnClickListener(v -> switchMode(modeKey));
    }

    private int dp(int value) {
        return Math.round(value * getResources().getDisplayMetrics().density);
    }

    private void switchMode(String mode) {
        if (isCapturing || galleryOpen) return;
        scanMode = mode;
        invalidateAutoCaptureFrames();
        if (!supportsBatchForMode(mode)) {
            batchEnabled = false;
        }
        if (cameraReady) configureGuideForMode(mode);
        updateAutoButtonUi();
        updateModeTabsUi();
        updateBatchToggleUi();
    }

    private boolean supportsBatchForMode(String mode) {
        return "doc".equals(mode) || "book".equals(mode) || "whiteboard".equals(mode);
    }

    private void updateModeTabsUi() {
        String activeKey = "id_back".equals(scanMode) ? "id_front" : scanMode;
        for (Map.Entry<String, TextView> entry : modeViews.entrySet()) {
            String key = entry.getKey();
            TextView tv = entry.getValue();
            String baseLabel = modeLabels.get(key);
            boolean selected = key.equals(activeKey);
            if (selected) {
                tv.setText(baseLabel);
                tv.setBackgroundResource(R.drawable.bg_pill_teal);
                tv.setSelected(true);
                tv.setTextColor(Color.WHITE);
                tv.setTypeface(null, Typeface.BOLD);
                tv.setTextSize(14f);
                hsvCamModes.post(() -> {
                    int scrollX = tv.getLeft() - (hsvCamModes.getWidth() - tv.getWidth()) / 2;
                    hsvCamModes.smoothScrollTo(Math.max(0, scrollX), 0);
                });
            } else {
                tv.setText(baseLabel);
                tv.setBackgroundColor(Color.TRANSPARENT);
                tv.setSelected(false);
                tv.setTextColor(Color.parseColor("#CBD5E1"));
                tv.setTypeface(null, Typeface.NORMAL);
                tv.setTextSize(13f);
            }
        }
    }

    private void updateBatchToggleUi() {
        boolean canBatch = supportsBatchForMode(scanMode);
        layoutBatchToggle.setVisibility(canBatch ? View.VISIBLE : View.INVISIBLE);
        if (batchEnabled && canBatch) {
            btnToggleBatch.setBackgroundResource(R.drawable.bg_pill_teal);
            btnToggleBatch.setTextColor(Color.WHITE);
            btnToggleBatch.setTypeface(null, Typeface.BOLD);
            btnToggleSingle.setBackgroundColor(Color.TRANSPARENT);
            btnToggleSingle.setTextColor(Color.parseColor("#CBD5E1"));
            btnToggleSingle.setTypeface(null, Typeface.NORMAL);
        } else {
            btnToggleSingle.setBackgroundResource(R.drawable.bg_pill_teal);
            btnToggleSingle.setTextColor(Color.WHITE);
            btnToggleSingle.setTypeface(null, Typeface.BOLD);
            btnToggleBatch.setBackgroundColor(Color.TRANSPARENT);
            btnToggleBatch.setTextColor(Color.parseColor("#CBD5E1"));
            btnToggleBatch.setTypeface(null, Typeface.NORMAL);
        }
        updateBatchUi();
    }

    private void updateBatchUi() {
        if (!capturedUris.isEmpty()) {
            btnDone.setVisibility(View.VISIBLE);
            btnDone.setText("✓ সম্পন্ন (" + capturedUris.size() + ")");
        } else {
            btnDone.setVisibility(View.INVISIBLE);
        }
    }

    private void updateAutoButtonUi() {
        boolean supported = supportsBatchForMode(scanMode);
        btnAutoSelect.setVisibility(supported ? View.VISIBLE : View.GONE);
        btnAutoSelect.setText(autoCaptureEnabled ? "অটো চালু" : "অটো বন্ধ");
        btnAutoSelect.setContentDescription(autoCaptureEnabled
                ? "অটো ক্যাপচার চালু, বন্ধ করতে চাপুন"
                : "অটো ক্যাপচার বন্ধ, চালু করতে চাপুন");
        btnAutoSelect.setBackgroundResource(autoCaptureEnabled
                ? R.drawable.bg_pill_teal : R.drawable.bg_pill_dark);
    }

    private void triggerFocusAt(float x, float y) {
        if (liveQuadOverlay != null && x > 0f && y > 0f) {
            liveQuadOverlay.showFocusPoint(x, y);
        }
        if (boundCamera == null || viewFinder == null) return;
        try {
            androidx.camera.core.MeteringPointFactory factory = viewFinder.getMeteringPointFactory();
            androidx.camera.core.MeteringPoint point = factory.createPoint(x, y);
            androidx.camera.core.FocusMeteringAction action = new androidx.camera.core.FocusMeteringAction.Builder(
                    point,
                    androidx.camera.core.FocusMeteringAction.FLAG_AF | androidx.camera.core.FocusMeteringAction.FLAG_AE
            ).setAutoCancelDuration(3, java.util.concurrent.TimeUnit.SECONDS).build();
            boundCamera.getCameraControl().startFocusAndMetering(action);
        } catch (Exception ignored) {}
    }

    private void finishBatchReturn() {
        if (isCapturing) return;
        Intent data = new Intent();
        if (!capturedUris.isEmpty()) {
            data.setData(Uri.parse(capturedUris.get(0)));
            data.putStringArrayListExtra(EXTRA_BATCH_URIS, capturedUris);
            data.putStringArrayListExtra(EXTRA_BATCH_QUADS, capturedQuads);
            data.putExtra(EXTRA_SCAN_MODE, scanMode);
            data.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
            setResult(RESULT_OK, data);
        } else {
            setResult(RESULT_CANCELED);
        }
        finish();
    }

    private void configureGuideForMode(String mode) {
        float density = getResources().getDisplayMetrics().density;
        FrameLayout.LayoutParams lp = (FrameLayout.LayoutParams) viewScanGuide.getLayoutParams();
        lp.gravity = Gravity.CENTER;

        if ("passport".equals(mode)) {
            tvHint.setText("মুখ, গলা ও কাঁধ ফ্রেমের মাঝখানে রাখুন");
            lp.width = Math.round(240 * density);
            lp.height = Math.round(310 * density);
        } else if ("id_front".equals(mode)) {
            tvHint.setText("আইডি কার্ডের সামনের দিক ফ্রেমে রাখুন");
            lp.width = FrameLayout.LayoutParams.MATCH_PARENT;
            lp.height = Math.round(215 * density);
        } else if ("id_back".equals(mode)) {
            tvHint.setText("আইডি কার্ডের পেছনের দিক ফ্রেমে রাখুন");
            lp.width = FrameLayout.LayoutParams.MATCH_PARENT;
            lp.height = Math.round(215 * density);
        } else if ("book".equals(mode)) {
            tvHint.setText("বইয়ের ২ পেজ ফ্রেমে রাখুন — অটো স্প্লিট হবে");
            lp.width = FrameLayout.LayoutParams.MATCH_PARENT;
            lp.height = FrameLayout.LayoutParams.MATCH_PARENT;
        } else if ("whiteboard".equals(mode)) {
            tvHint.setText("হোয়াইটবোর্ড বা স্লাইড ফ্রেমে রাখুন");
            lp.width = FrameLayout.LayoutParams.MATCH_PARENT;
            lp.height = FrameLayout.LayoutParams.MATCH_PARENT;
        } else if ("qr".equals(mode)) {
            tvHint.setText("QR কোড বা বারকোড ফ্রেমের মাঝে রাখুন");
            lp.width = Math.round(230 * density);
            lp.height = Math.round(230 * density);
        } else if ("ocr".equals(mode) || "word".equals(mode) || "excel".equals(mode)) {
            tvHint.setText("লেখা বা টেবিল স্পষ্টভাবে ফ্রেমে রাখুন");
            lp.width = FrameLayout.LayoutParams.MATCH_PARENT;
            lp.height = FrameLayout.LayoutParams.MATCH_PARENT;
        } else if ("count".equals(mode)) {
            tvHint.setText("গণনার বস্তুগুলো ফ্রেমে রাখুন ও শাটার চাপুন");
            lp.width = FrameLayout.LayoutParams.MATCH_PARENT;
            lp.height = FrameLayout.LayoutParams.MATCH_PARENT;
        } else {
            tvHint.setText("ডকুমেন্ট ফ্রেমে রাখুন");
            lp.width = FrameLayout.LayoutParams.MATCH_PARENT;
            lp.height = FrameLayout.LayoutParams.MATCH_PARENT;
        }
        viewScanGuide.setLayoutParams(lp);
    }

    private void cycleFlashMode() {
        if (flashMode == ImageCapture.FLASH_MODE_AUTO) {
            flashMode = ImageCapture.FLASH_MODE_ON;
            btnFlash.setText("⚡ অন");
        } else if (flashMode == ImageCapture.FLASH_MODE_ON) {
            flashMode = ImageCapture.FLASH_MODE_OFF;
            btnFlash.setText("⚡ অফ");
        } else {
            flashMode = ImageCapture.FLASH_MODE_AUTO;
            btnFlash.setText("⚡ অটো");
        }
        if (imageCapture != null) {
            imageCapture.setFlashMode(flashMode);
        }
    }

    private void toggleCameraLens() {
        if (!cameraReady || !hasBothLenses || isCapturing || galleryOpen) return;
        lensFacing = (lensFacing == CameraSelector.LENS_FACING_BACK)
                ? CameraSelector.LENS_FACING_FRONT
                : CameraSelector.LENS_FACING_BACK;
        startCamera();
    }

    private boolean shouldRunQuadDetection() {
        return "doc".equals(scanMode) || "book".equals(scanMode) || "whiteboard".equals(scanMode)
                || "id_front".equals(scanMode) || "id_back".equals(scanMode)
                || "ocr".equals(scanMode) || "word".equals(scanMode) || "excel".equals(scanMode);
    }

    private void processLiveFrame(Bitmap bmp, boolean isDirectPreviewCoords) {
        if (bmp == null || !cameraResumed || !cameraReady) return;
        final int session = captureSession;
        try {
            PointF[] quad = NativeImageUtils.detectDocumentQuadLive(bmp);
            if (!cameraResumed || session != captureSession || isCapturing) return;
            if (quad != null) {
                boolean usableForAutoCapture = hasUsableAutoCaptureOutline(quad);
                final long detectedAt = SystemClock.elapsedRealtime();
                missedFrames = 0;
                final PointF[] previousQuad = prevQuad;
                boolean steady = isQuadSteady(previousQuad, quad);
                if (previousQuad != null) {
                    // Adaptive Kalman-style deadband smoothing: rock-steady when still, fast snap on page change
                    float maxDelta = 0f;
                    for (int i = 0; i < 4; i++) {
                        float d = (float) Math.hypot(previousQuad[i].x - quad[i].x, previousQuad[i].y - quad[i].y);
                        if (d > maxDelta) maxDelta = d;
                    }
                    float alpha = maxDelta < 0.008f ? 0.14f : (maxDelta < 0.035f ? 0.42f : 0.78f);
                    float inv = 1.0f - alpha;
                    for (int i = 0; i < 4; i++) {
                        quad[i].x = previousQuad[i].x * inv + quad[i].x * alpha;
                        quad[i].y = previousQuad[i].y * inv + quad[i].y * alpha;
                    }
                }
                prevQuad = quad;
                steadyCount = steady ? (steadyCount + 1) : 1;
                boolean locked = steadyCount >= 2;
                if (isDirectPreviewCoords) {
                    liveQuadOverlay.setDetectedQuad(quad, locked, 0, 0);
                } else {
                    liveQuadOverlay.setDetectedQuad(quad, locked, bmp.getWidth(), bmp.getHeight());
                }
                runOnUiThread(() -> {
                    if (!canUseFrame(session)) return;
                    if (autoCaptureEnabled && supportsBatchForMode(scanMode)) {
                        if (SystemClock.elapsedRealtime() - detectedAt > 500L) return;
                        if (autoCaptureGate.onFrame(detectedAt, usableForAutoCapture, steady)) {
                            capturePhoto();
                            return;
                        }
                        showLiveHint(autoCaptureGate.isWaitingForRemoval()
                                ? "পেজটি ফ্রেম থেকে সরান, তারপর পরের পেজ ধরুন"
                                : "অটো ক্যাপচারের জন্য পেজটি স্থির রাখুন");
                    } else {
                        showLiveHint("ডকুমেন্টের কিনারা পাওয়া গেছে — ছবি তুলতে শাটার চাপুন");
                    }
                });
            } else {
                final long detectedAt = SystemClock.elapsedRealtime();
                runOnUiThread(() -> {
                    if (canUseFrame(session) && autoCaptureEnabled && supportsBatchForMode(scanMode)
                            && SystemClock.elapsedRealtime() - detectedAt <= 500L) {
                        autoCaptureGate.onFrame(detectedAt, false, false);
                    }
                });
                missedFrames++;
                if (missedFrames >= 4) {
                    prevQuad = null;
                    steadyCount = 0;
                    liveQuadOverlay.setDetectedQuad(null, false);
                    runOnUiThread(() -> {
                        if (canUseFrame(session) && capturedUris.isEmpty()) {
                            showLiveHint("ডকুমেন্ট ফ্রেমে রাখুন বা নিজে ছবি তুলুন");
                        }
                    });
                }
            }
        } catch (Throwable ignored) {}
    }

    private void showLiveHint(String message) {
        // Avoid duplicate accessibility announcements at the analyzer's frame rate.
        if (!message.contentEquals(tvHint.getText())) tvHint.setText(message);
    }

    private boolean hasUsableAutoCaptureOutline(PointF[] quad) {
        if (quad.length != 4) return false;
        float[] normalized = new float[8];
        for (int i = 0; i < 4; i++) {
            normalized[i * 2] = quad[i].x;
            normalized[i * 2 + 1] = quad[i].y;
        }
        return AutoCaptureGate.isUsableQuad(normalized);
    }

    private boolean autoModeFrameRelevant(int session) {
        return cameraResumed && cameraReady && session == captureSession;
    }

    private boolean canUseFrame(int session) {
        return autoModeFrameRelevant(session) && !isCapturing && !galleryOpen
                && !isDestroyed() && !isFinishing()
                && SystemClock.elapsedRealtime() >= captureCooldownUntil;
    }

    private void invalidateAutoCaptureFrames() {
        captureSession++;
        autoCaptureGate.resetStability();
        steadyCount = 0;
        prevQuad = null;
    }

    private void startPreviewFallbackLoop() {
        stopPreviewFallbackLoop();
        final int generation = bindingGeneration;
        previewPollTask = new Runnable() {
            @Override
            public void run() {
                if (isFinishing() || isDestroyed() || !cameraReady || generation != bindingGeneration) return;
                long now = SystemClock.elapsedRealtime();
                // Run direct TextureView bitmap AI analysis whenever ImageAnalysis isn't delivering frames
                // (e.g., LEGACY/LIMITED Camera2 devices that only allow 2 hardware streams)
                boolean analysisStalled = (now - lastImageAnalysisMs) > 950L;
                if (cameraResumed && analysisStalled && !isCapturing && !previewAnalyzeBusy && now >= captureCooldownUntil) {
                    if (shouldRunQuadDetection()) {
                        Bitmap snap = viewFinder != null ? viewFinder.getBitmap() : null;
                        if (snap != null) {
                            previewAnalyzeBusy = true;
                            analysisExecutor.execute(() -> {
                                try {
                                    if (generation == bindingGeneration) processLiveFrame(snap, true);
                                } finally {
                                    snap.recycle();
                                    previewAnalyzeBusy = false;
                                }
                            });
                        }
                    } else if (liveQuadOverlay != null) {
                        liveQuadOverlay.setDetectedQuad(null, false);
                    }
                }
                previewPollHandler.postDelayed(this, 220L);
            }
        };
        previewPollHandler.postDelayed(previewPollTask, 450L);
    }

    private void stopPreviewFallbackLoop() {
        if (previewPollTask != null) {
            previewPollHandler.removeCallbacks(previewPollTask);
            previewPollTask = null;
        }
    }

    private void attachFocusListeners() {
        viewFinder.setOnTouchListener((v, event) -> {
            if (event.getAction() == android.view.MotionEvent.ACTION_UP) {
                triggerFocusAt(event.getX(), event.getY());

            }
            return true;
        });
        viewFinder.post(() -> triggerFocusAt(viewFinder.getWidth() * 0.5f, viewFinder.getHeight() * 0.5f));
    }

    private void startCamera() {
        stopOwnedCamera();
        final int generation = bindingGeneration;
        setCameraStage(CameraStage.STARTING);
        ListenableFuture<ProcessCameraProvider> future = ProcessCameraProvider.getInstance(this);
        future.addListener(() -> {
            if (isFinishing() || isDestroyed() || generation != bindingGeneration) return;
            try {
                ProcessCameraProvider provider = future.get();
                cameraProvider = provider;
                boolean hasBack = provider.hasCamera(CameraSelector.DEFAULT_BACK_CAMERA);
                boolean hasFront = provider.hasCamera(CameraSelector.DEFAULT_FRONT_CAMERA);
                hasBothLenses = hasBack && hasFront;
                CameraAvailabilityPolicy.Lens lens = CameraAvailabilityPolicy.selectLens(
                        lensFacing == CameraSelector.LENS_FACING_FRONT
                                ? CameraAvailabilityPolicy.Lens.FRONT : CameraAvailabilityPolicy.Lens.BACK,
                        hasBack, hasFront);
                if (lens == CameraAvailabilityPolicy.Lens.NONE) {
                    setCameraStage(CameraStage.NO_CAMERA);
                    return;
                }
                lensFacing = lens == CameraAvailabilityPolicy.Lens.FRONT
                        ? CameraSelector.LENS_FACING_FRONT : CameraSelector.LENS_FACING_BACK;
                CameraSelector selector = new CameraSelector.Builder().requireLensFacing(lensFacing).build();
                try {
                    bindOwnedCamera(provider, selector, generation, true);
                } catch (Exception analysisBindingFailed) {
                    unbindOwnedUseCases();
                    // Lower-end camera devices may not support a third concurrent analysis stream.
                    bindOwnedCamera(provider, selector, generation, false);
                }
                setCameraStage(CameraStage.READY);
                attachFocusListeners();
                startPreviewFallbackLoop();
            } catch (Exception e) {
                stopOwnedCamera();
                if (!canAccessCamera()) evaluateCameraAccess(false);
                else setCameraStage(CameraStage.FAILED);
            }
        }, ContextCompat.getMainExecutor(this));
    }

    private void bindOwnedCamera(ProcessCameraProvider provider, CameraSelector selector,
                                 int generation, boolean addAnalysis) {
        Preview preview = new Preview.Builder().build();
        preview.setSurfaceProvider(viewFinder.getSurfaceProvider());
        ImageCapture capture = new ImageCapture.Builder()
                .setCaptureMode(ImageCapture.CAPTURE_MODE_MINIMIZE_LATENCY)
                .setFlashMode(flashMode)
                .build();
        if (addAnalysis) {
            ImageAnalysis analysis = new ImageAnalysis.Builder()
                    .setTargetResolution(new android.util.Size(640, 480))
                    .setBackpressureStrategy(ImageAnalysis.STRATEGY_KEEP_ONLY_LATEST)
                    .build();
            analysis.setAnalyzer(analysisExecutor, frame -> {
                Bitmap bmp = null;
                try {
                    if (generation != bindingGeneration || !cameraReady) return;
                    long now = SystemClock.elapsedRealtime();
                    lastImageAnalysisMs = now;
                    if (!cameraResumed || isCapturing || now < captureCooldownUntil
                            || !shouldRunQuadDetection() || now - lastAnalysisMs < 160L) return;
                    lastAnalysisMs = now;
                    bmp = frame.toBitmap();
                    int rotation = frame.getImageInfo().getRotationDegrees();
                    if (rotation != 0 && bmp != null) {
                        Bitmap rotated = NativeImageUtils.rotateBitmap(bmp, rotation);
                        if (rotated != bmp) bmp.recycle();
                        bmp = rotated;
                    }
                    if (generation == bindingGeneration) processLiveFrame(bmp, false);
                } catch (RuntimeException e) {
                    // Some devices produce frames that cannot convert to bitmap; poll preview instead.
                    lastImageAnalysisMs = 0L;
                } finally {
                    if (bmp != null) bmp.recycle();
                    frame.close();
                }
            });
            ownedUseCases = new UseCase[]{preview, capture, analysis};
        } else {
            ownedUseCases = new UseCase[]{preview, capture};
        }
        boundCamera = provider.bindToLifecycle(this, selector, ownedUseCases);
        imageCapture = capture;
    }

    private void unbindOwnedUseCases() {
        for (UseCase useCase : ownedUseCases) {
            if (useCase instanceof ImageAnalysis) ((ImageAnalysis) useCase).clearAnalyzer();
        }
        if (cameraProvider != null && ownedUseCases.length > 0) cameraProvider.unbind(ownedUseCases);
        ownedUseCases = new UseCase[0];
        imageCapture = null;
        boundCamera = null;
    }

    private void stopOwnedCamera() {
        bindingGeneration++;
        cameraReady = false;
        stopPreviewFallbackLoop();
        unbindOwnedUseCases();
        invalidateAutoCaptureFrames();
        lastImageAnalysisMs = 0L;
        lastAnalysisMs = 0L;
        liveQuadOverlay.setDetectedQuad(null, false);
    }

    private boolean isQuadSteady(PointF[] a, PointF[] b) {
        if (a == null || b == null || a.length != 4 || b.length != 4) return false;
        float maxDelta = 0f;
        for (int i = 0; i < 4; i++) {
            float d = (float) Math.hypot(a[i].x - b[i].x, a[i].y - b[i].y);
            if (d > maxDelta) maxDelta = d;
        }
        return maxDelta < 0.045f;
    }

    private void capturePhoto() {
        if (imageCapture == null || !cameraReady || !cameraResumed || isCapturing || galleryOpen || isFinishing()) {
            return;
        }
        isCapturing = true;
        autoCaptureGate.onCaptureStarted();
        final String lockedQuadStr = NativeImageUtils.serializeQuad(prevQuad);
        setCameraControlsEnabled();
        tvHint.setText("⏳ ক্যাপচার হচ্ছে...");

        File photoFile = new File(getCacheDir(), "camlab_scan_" + System.currentTimeMillis() + ".jpg");
        ImageCapture.OutputFileOptions outputOptions =
                new ImageCapture.OutputFileOptions.Builder(photoFile).build();

        imageCapture.takePicture(
                outputOptions,
                ContextCompat.getMainExecutor(this),
                new ImageCapture.OnImageSavedCallback() {
                    @Override
                    public void onImageSaved(@NonNull ImageCapture.OutputFileResults outputFileResults) {
                        if (isFinishing() || isDestroyed()) {
                            photoFile.delete();
                            return;
                        }
                        Uri fileUri = FileProvider.getUriForFile(
                                InAppCameraActivity.this,
                                getPackageName() + ".fileprovider",
                                photoFile
                        );
                        if (batchEnabled && supportsBatchForMode(scanMode)) {
                            capturedUris.add(fileUri.toString());
                            capturedQuads.add(lockedQuadStr);
                            isCapturing = false;
                            invalidateAutoCaptureFrames();
                            captureCooldownUntil = SystemClock.elapsedRealtime() + 350L;
                            setCameraControlsEnabled();
                            updateBatchUi();
                            tvHint.setText("✅ " + capturedUris.size() + "টি পেজ স্ক্যান হয়েছে — পরের পেজ ধরুন বা সম্পন্ন চাপুন");
                            Toast.makeText(InAppCameraActivity.this, "✅ পেজ " + capturedUris.size() + " যুক্ত হয়েছে!", Toast.LENGTH_SHORT).show();
                            return;
                        }
                        Intent data = new Intent();
                        data.setData(fileUri);
                        data.putExtra(EXTRA_SCAN_MODE, scanMode);
                        data.putExtra(EXTRA_SINGLE_QUAD, lockedQuadStr);
                        data.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
                        setResult(RESULT_OK, data);
                        finish();
                    }

                    @Override
                    public void onError(@NonNull ImageCaptureException exception) {
                        photoFile.delete();
                        if (isFinishing() || isDestroyed()) return;
                        isCapturing = false;
                        invalidateAutoCaptureFrames();
                        setCameraControlsEnabled();
                        tvHint.setText("ছবি তোলা ব্যর্থ হয়েছে — আবার চেষ্টা করুন");
                        Toast.makeText(InAppCameraActivity.this,
                                "ছবি তোলা ব্যর্থ: " + exception.getMessage(),
                                Toast.LENGTH_SHORT).show();
                    }
                }
        );
    }

    @Override
    protected void onResume() {
        super.onResume();
        invalidateAutoCaptureFrames();
        cameraResumed = true;
        evaluateCameraAccess(false);
    }

    @Override
    protected void onSaveInstanceState(Bundle outState) {
        outState.putBoolean(STATE_PERMISSION_PENDING, permissionPending);
        super.onSaveInstanceState(outState);
    }

    @Override
    protected void onPause() {
        cameraResumed = false;
        invalidateAutoCaptureFrames();
        super.onPause();
    }

    @Override
    protected void onDestroy() {
        stopOwnedCamera();
        analysisExecutor.shutdown();
        super.onDestroy();
    }
}
