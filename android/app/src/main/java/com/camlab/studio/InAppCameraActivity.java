package com.camlab.studio;

import android.Manifest;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.graphics.Bitmap;
import android.graphics.Color;
import android.graphics.PointF;
import android.graphics.Typeface;
import android.net.Uri;
import android.os.Bundle;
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
    private TextView btnToggleSingle;
    private TextView btnToggleBatch;
    private View layoutBatchToggle;
    private HorizontalScrollView hsvCamModes;

    private final Map<String, TextView> modeViews = new LinkedHashMap<>();
    private final Map<String, String> modeLabels = new LinkedHashMap<>();
    private final ArrayList<String> capturedUris = new ArrayList<>();
    private final ArrayList<String> capturedQuads = new ArrayList<>();
    private long captureCooldownUntil = 0L;

    private ImageCapture imageCapture;
    private androidx.camera.core.Camera boundCamera;
    private int lensFacing = CameraSelector.LENS_FACING_BACK;
    private int flashMode = ImageCapture.FLASH_MODE_AUTO;
    private String scanMode = "doc";
    private boolean batchEnabled = true; // Continuous one-by-one scanning by default

    private boolean autoSelectEnabled = false; // Manual shutter only — never auto-click
    private volatile boolean isCapturing = false;
    private long lastAnalysisMs = 0L;
    private PointF[] prevQuad = null;
    private int steadyCount = 0;
    private int missedFrames = 0;
    private final ExecutorService analysisExecutor = Executors.newSingleThreadExecutor();

    private ActivityResultLauncher<String> permLauncher;
    private ActivityResultLauncher<String> galleryLauncher;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        NativeImageUtils.ensureOpenCV();
        AiDocumentDetector.warmUpAsync(this);
        setContentView(R.layout.activity_in_app_camera);

        SharedPreferences prefs = getSharedPreferences("camlab_prefs", MODE_PRIVATE);
        autoSelectEnabled = false; // User shutter click only — never auto-click

        viewFinder = findViewById(R.id.view_finder);
        liveQuadOverlay = findViewById(R.id.live_quad_overlay);
        viewScanGuide = findViewById(R.id.view_scan_guide);
        tvHint = findViewById(R.id.tv_cam_hint);
        btnFlash = findViewById(R.id.btn_cam_flash);
        btnSwitch = findViewById(R.id.btn_cam_switch);
        btnAutoSelect = findViewById(R.id.btn_cam_autoselect);
        btnShutter = findViewById(R.id.btn_cam_shutter);
        btnDone = findViewById(R.id.btn_cam_done);
        btnGallery = findViewById(R.id.btn_cam_gallery);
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
            if (uri == null) return;
            if (batchEnabled) {
                capturedUris.add(uri.toString());
                capturedQuads.add("");
                updateBatchUi();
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
        btnGallery.setOnClickListener(v -> galleryLauncher.launch("image/*"));

        btnToggleSingle.setOnClickListener(v -> {
            batchEnabled = false;
            updateBatchToggleUi();
        });
        btnToggleBatch.setOnClickListener(v -> {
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
            triggerFocusAt(viewFinder.getWidth() * 0.5f, viewFinder.getHeight() * 0.5f);
            Toast.makeText(this, "🎯 অটো ফোকাস লক করা হয়েছে", Toast.LENGTH_SHORT).show();
        });

        findViewById(R.id.btn_cam_grid).setOnClickListener(v -> {
            boolean next = !liveQuadOverlay.isShowGrid();
            liveQuadOverlay.setShowGrid(next);
            viewScanGuide.setVisibility(next ? View.VISIBLE : View.INVISIBLE);
            Toast.makeText(this, next ? "গ্রিড চালু" : "গ্রিড বন্ধ", Toast.LENGTH_SHORT).show();
        });

        configureGuideForMode(scanMode);
        updateModeTabsUi();
        updateBatchToggleUi();

        permLauncher = registerForActivityResult(new ActivityResultContracts.RequestPermission(), granted -> {
            if (granted) {
                startCamera();
            } else {
                Toast.makeText(this, "ক্যামেরা পারমিশন ছাড়া স্ক্যান করা যাবে না!", Toast.LENGTH_LONG).show();
                setResult(RESULT_CANCELED);
                finish();
            }
        });

        if (ContextCompat.checkSelfPermission(this, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) {
            startCamera();
        } else {
            permLauncher.launch(Manifest.permission.CAMERA);
        }
    }

    private void registerModeTab(String modeKey, int viewId, String label) {
        TextView tv = findViewById(viewId);
        modeViews.put(modeKey, tv);
        modeLabels.put(modeKey, label);
        tv.setOnClickListener(v -> switchMode(modeKey));
    }

    private void switchMode(String mode) {
        scanMode = mode;
        steadyCount = 0;
        if (!supportsBatchForMode(mode)) {
            batchEnabled = false;
        }
        configureGuideForMode(mode);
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
                tv.setText("• " + baseLabel + " •");
                tv.setTextColor(Color.WHITE);
                tv.setTypeface(null, Typeface.BOLD);
                tv.setTextSize(14f);
                hsvCamModes.post(() -> {
                    int scrollX = tv.getLeft() - (hsvCamModes.getWidth() - tv.getWidth()) / 2;
                    hsvCamModes.smoothScrollTo(Math.max(0, scrollX), 0);
                });
            } else {
                tv.setText(baseLabel);
                tv.setTextColor(Color.parseColor("#94A3B8"));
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
        btnAutoSelect.setText("🎯 ফোকাস");
        btnAutoSelect.setBackgroundResource(R.drawable.bg_pill_teal);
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
        lensFacing = (lensFacing == CameraSelector.LENS_FACING_BACK)
                ? CameraSelector.LENS_FACING_FRONT
                : CameraSelector.LENS_FACING_BACK;
        startCamera();
    }

    private boolean shouldRunQuadDetection() {
        return "doc".equals(scanMode) || "book".equals(scanMode) || "whiteboard".equals(scanMode)
                || "id_front".equals(scanMode) || "id_back".equals(scanMode);
    }

    private void startCamera() {
        ListenableFuture<ProcessCameraProvider> future = ProcessCameraProvider.getInstance(this);
        future.addListener(() -> {
            try {
                ProcessCameraProvider provider = future.get();
                Preview preview = new Preview.Builder().build();
                preview.setSurfaceProvider(viewFinder.getSurfaceProvider());

                imageCapture = new ImageCapture.Builder()
                        .setCaptureMode(ImageCapture.CAPTURE_MODE_MAXIMIZE_QUALITY)
                        .setFlashMode(flashMode)
                        .build();

                ImageAnalysis imageAnalysis = new ImageAnalysis.Builder()
                        .setTargetResolution(new android.util.Size(640, 480))
                        .setOutputImageFormat(ImageAnalysis.OUTPUT_IMAGE_FORMAT_RGBA_8888)
                        .setBackpressureStrategy(ImageAnalysis.STRATEGY_KEEP_ONLY_LATEST)
                        .build();

                imageAnalysis.setAnalyzer(analysisExecutor, imageProxy -> {
                    long now = System.currentTimeMillis();
                    if (isCapturing || now < captureCooldownUntil || !shouldRunQuadDetection() || (now - lastAnalysisMs) < 160) {
                        if (!shouldRunQuadDetection()) {
                            liveQuadOverlay.setDetectedQuad(null, false);
                        }
                        imageProxy.close();
                        return;
                    }
                    lastAnalysisMs = now;
                    try {
                        Bitmap bmp = imageProxy.toBitmap();
                        int rot = imageProxy.getImageInfo().getRotationDegrees();
                        if (rot != 0) bmp = NativeImageUtils.rotateBitmap(bmp, rot);
                        PointF[] quad = NativeImageUtils.detectDocumentQuadLive(bmp);
                        if (quad != null) {
                            missedFrames = 0;
                            boolean steady = isQuadSteady(prevQuad, quad);
                            if (prevQuad != null) {
                                for (int i = 0; i < 4; i++) {
                                    quad[i].x = prevQuad[i].x * 0.45f + quad[i].x * 0.55f;
                                    quad[i].y = prevQuad[i].y * 0.45f + quad[i].y * 0.55f;
                                }
                            }
                            prevQuad = quad;
                            steadyCount = steady ? (steadyCount + 1) : 1;
                            boolean locked = steadyCount >= 2;
                            liveQuadOverlay.setDetectedQuad(quad, locked, bmp.getWidth(), bmp.getHeight());
                            runOnUiThread(() -> {
                                if (!isCapturing) {
                                    tvHint.setText("✨ ডকুমেন্ট শনাক্ত হয়েছে — ছবি তুলতে শাটার চাপুন");
                                }
                            });
                        } else {
                            missedFrames++;
                            if (missedFrames >= 4) {
                                prevQuad = null;
                                steadyCount = 0;
                                liveQuadOverlay.setDetectedQuad(null, false);
                            }
                        }
                    } catch (Exception ignored) {
                    } finally {
                        imageProxy.close();
                    }
                });

                CameraSelector selector = new CameraSelector.Builder()
                        .requireLensFacing(lensFacing)
                        .build();

                provider.unbindAll();
                boundCamera = provider.bindToLifecycle(this, selector, preview, imageCapture, imageAnalysis);
                viewFinder.setOnTouchListener((v, event) -> {
                    if (event.getAction() == android.view.MotionEvent.ACTION_UP) {
                        triggerFocusAt(event.getX(), event.getY());
                        Toast.makeText(InAppCameraActivity.this, "🎯 ফোকাস লক করা হয়েছে", Toast.LENGTH_SHORT).show();
                    }
                    return true;
                });
                viewFinder.post(() -> triggerFocusAt(viewFinder.getWidth() * 0.5f, viewFinder.getHeight() * 0.5f));
            } catch (Exception e) {
                try {
                    ProcessCameraProvider provider = future.get();
                    Preview preview = new Preview.Builder().build();
                    preview.setSurfaceProvider(viewFinder.getSurfaceProvider());
                    imageCapture = new ImageCapture.Builder().build();
                    provider.unbindAll();
                    provider.bindToLifecycle(this, CameraSelector.DEFAULT_BACK_CAMERA, preview, imageCapture);
                } catch (Exception ex) {
                    Toast.makeText(this, "ক্যামেরা চালু করা যায়নি: " + ex.getMessage(), Toast.LENGTH_SHORT).show();
                }
            }
        }, ContextCompat.getMainExecutor(this));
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
        if (imageCapture == null || isCapturing) {
            return;
        }
        isCapturing = true;
        final String lockedQuadStr = NativeImageUtils.serializeQuad(prevQuad);
        btnShutter.setEnabled(false);
        btnShutter.setAlpha(0.55f);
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
                        Uri fileUri = FileProvider.getUriForFile(
                                InAppCameraActivity.this,
                                getPackageName() + ".fileprovider",
                                photoFile
                        );
                        if (batchEnabled && supportsBatchForMode(scanMode)) {
                            capturedUris.add(fileUri.toString());
                            capturedQuads.add(lockedQuadStr);
                            isCapturing = false;
                            steadyCount = 0;
                            captureCooldownUntil = System.currentTimeMillis() + 350L;
                            btnShutter.setEnabled(true);
                            btnShutter.setAlpha(1f);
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
                        isCapturing = false;
                        steadyCount = 0;
                        btnShutter.setEnabled(true);
                        btnShutter.setAlpha(1f);
                        tvHint.setText("ছবি তোলা ব্যর্থ হয়েছে — আবার চেষ্টা করুন");
                        Toast.makeText(InAppCameraActivity.this,
                                "ছবি তোলা ব্যর্থ: " + exception.getMessage(),
                                Toast.LENGTH_SHORT).show();
                    }
                }
        );
    }

    @Override
    protected void onDestroy() {
        super.onDestroy();
        analysisExecutor.shutdown();
    }
}
