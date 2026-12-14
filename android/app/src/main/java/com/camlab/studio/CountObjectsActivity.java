package com.camlab.studio;

import android.Manifest;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.graphics.Bitmap;
import android.graphics.PointF;
import android.net.Uri;
import android.os.Bundle;
import android.view.View;
import android.widget.TextView;
import android.widget.Toast;

import androidx.activity.result.ActivityResultLauncher;
import androidx.activity.result.contract.ActivityResultContracts;
import androidx.appcompat.app.AppCompatActivity;
import androidx.core.content.ContextCompat;

import java.io.File;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/**
 * Module 6: Interactive Offline Object Counter Activity.
 * Loads any photo (camera/gallery/passed URI), runs OpenCV auto-count centroid detection,
 * allows tapping anywhere to add/remove numbered green pins (1, 2, 3...), Undo, Clear, and Save JPG.
 */
public class CountObjectsActivity extends AppCompatActivity {

    public static final String EXTRA_IMAGE_URI = "image_uri";

    private CountOverlayView countOverlayView;
    private TextView tvCountBadge;
    private TextView tvEmpty;
    private TextView tvHint;

    private Bitmap currentBitmap;
    private final ExecutorService executor = Executors.newSingleThreadExecutor();

    private ActivityResultLauncher<Intent> cameraLauncher;
    private ActivityResultLauncher<String> galleryLauncher;
    private ActivityResultLauncher<String> cameraPermLauncher;
    private ActivityResultLauncher<Intent> localModelChooser;
    private Uri verifiedModel;
    private boolean aiBusy;
    private int imageGeneration;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        NativeImageUtils.ensureOpenCV();
        setContentView(R.layout.activity_count_objects);

        countOverlayView = findViewById(R.id.count_overlay_view);
        tvCountBadge = findViewById(R.id.tv_count_badge);
        tvEmpty = findViewById(R.id.tv_count_empty);
        tvHint = findViewById(R.id.tv_count_hint);

        countOverlayView.setOnPinCountChangedListener(count ->
                tvCountBadge.setText("মোট: " + count + "টি"));

        cameraLauncher = registerForActivityResult(new ActivityResultContracts.StartActivityForResult(), res -> {
            if (res.getResultCode() == RESULT_OK && res.getData() != null && res.getData().getData() != null) {
                loadImageUri(res.getData().getData(), true);
            }
        });

        galleryLauncher = registerForActivityResult(new ActivityResultContracts.GetContent(), uri -> {
            if (uri != null) {
                loadImageUri(uri, false);
            }
        });

        cameraPermLauncher = registerForActivityResult(new ActivityResultContracts.RequestPermission(), granted -> {
            if (granted) launchCamera();
            else Toast.makeText(this, "ক্যামেরা পারমিশন প্রয়োজন!", Toast.LENGTH_SHORT).show();
        });

        localModelChooser = registerForActivityResult(new ActivityResultContracts.StartActivityForResult(), result -> {
            if (result.getResultCode() == RESULT_OK && result.getData() != null
                    && result.getData().getData() != null) verifyModel(result.getData().getData());
        });
        findViewById(R.id.btn_count_ai).setOnClickListener(v -> showAiCountOptions());

        findViewById(R.id.btn_count_back).setOnClickListener(v -> finish());
        findViewById(R.id.btn_count_camera).setOnClickListener(v -> checkCameraAndLaunch());
        findViewById(R.id.btn_count_gallery).setOnClickListener(v -> galleryLauncher.launch("image/*"));
        findViewById(R.id.btn_count_auto).setOnClickListener(v -> runAutoCount());
        findViewById(R.id.btn_count_undo).setOnClickListener(v -> {
            if (!countOverlayView.undoLastPin()) {
                Toast.makeText(this, "মুছে ফেলার মতো কোনো পিন নেই", Toast.LENGTH_SHORT).show();
            }
        });
        findViewById(R.id.btn_count_clear).setOnClickListener(v -> {
            countOverlayView.clearPins();
            tvHint.setText("সব পিন মুছে ফেলা হয়েছে — ছবিতে ট্যাপ করে নতুন পিন দিন");
        });
        findViewById(R.id.btn_count_save).setOnClickListener(v -> saveAnnotatedImage());

        String passedUri = getIntent().getStringExtra(EXTRA_IMAGE_URI);
        if (passedUri != null && !passedUri.isEmpty()) {
            loadImageUri(Uri.parse(passedUri), true);
        }
    }

    private void chooseLocalModel() {
        Intent picker = new Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
                .setType("*/*").putExtra(Intent.EXTRA_LOCAL_ONLY, true)
                .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        try {
            localModelChooser.launch(picker);
        } catch (android.content.ActivityNotFoundException ex) {
            tvHint.setText("স্থানীয় ফাইল বাছাই খোলা যায়নি। হাতে পিন দিয়ে গণনা করুন।");
        }
    }

    private void showAiCountOptions() {
        if (aiBusy) return;
        androidx.appcompat.app.AlertDialog.Builder dialog = new androidx.appcompat.app.AlertDialog.Builder(this)
                .setTitle("ঐচ্ছিক অফলাইন AI গণনা");
        if (verifiedModel == null) {
            dialog.setMessage("মূল SSD-MobileNet V1 opset 12 ONNX ফাইল (২৮.১ MiB) নিজে বেছে নিন। "
                    + "অ্যাপ কোনো মডেল নামায় না। মডেল ছাড়াও হাতে পিন দিয়ে গণনা করা যায়।")
                    .setNegativeButton("বন্ধ", null).setPositiveButton("মডেল ফাইল বাছুন",
                            (d, n) -> chooseLocalModel()).show();
            return;
        }
        android.widget.LinearLayout options = new android.widget.LinearLayout(this);
        options.setOrientation(android.widget.LinearLayout.VERTICAL);
        int pad = Math.round(18 * getResources().getDisplayMetrics().density);
        options.setPadding(pad, pad, pad, pad);
        TextView note = new TextView(this);
        note.setText("একবারে একটি ধরন বাছুন। ছোট বা আংশিক ঢাকা বস্তু বাদ পড়তে পারে। আগে ফল পর্যালোচনা করুন।");
        options.addView(note);
        android.widget.Spinner types = new android.widget.Spinner(this);
        types.setContentDescription("বস্তুর ধরন");
        android.widget.ArrayAdapter<String> adapter = new android.widget.ArrayAdapter<>(this,
                android.R.layout.simple_spinner_item, CocoCountPolicy.categories());
        adapter.setDropDownViewResource(android.R.layout.simple_spinner_dropdown_item);
        types.setAdapter(adapter);
        options.addView(types);
        android.widget.CheckBox review = new android.widget.CheckBox(this);
        review.setText("কম স্কোরও দেখুন (৩০%; ভুল বেশি হতে পারে)");
        options.addView(review);
        dialog.setView(options).setNegativeButton("বন্ধ", null)
                .setNeutralButton("অন্য মডেল", (d, n) -> chooseLocalModel())
                .setPositiveButton("গণনা করুন", (d, n) -> runAiCount(types.getSelectedItemPosition(),
                        review.isChecked() ? .30f : CocoCountPolicy.DEFAULT_SCORE)).show();
    }

    private void setAiBusy(boolean busy) {
        aiBusy = busy;
        findViewById(R.id.btn_count_ai).setEnabled(!busy);
    }

    private void verifyModel(Uri uri) {
        if (aiBusy) return;
        setAiBusy(true);
        tvHint.setText("স্থানীয় মডেলের আকার ও SHA-256 পরীক্ষা হচ্ছে…");
        executor.execute(() -> {
            boolean match = false;
            try (java.io.InputStream input = getContentResolver().openInputStream(uri)) {
                CocoCountPolicy.verify(input, false);
                match = true;
            } catch (java.io.IOException | RuntimeException ignored) {}
            final boolean ready = match;
            runOnUiThread(() -> {
                if (isFinishing() || isDestroyed()) return;
                setAiBusy(false);
                if (ready) verifiedModel = uri;
                tvHint.setText(ready ? "মডেল যাচাই হয়েছে। AI গণনা থেকে বস্তুর ধরন বাছুন।"
                        : "ফাইলটি সমর্থিত মডেল নয় বা খোলা যায়নি। হাতে পিন দিয়ে গণনা করতে পারেন।");
            });
        });
    }

    private void runAiCount(int categoryIndex, float threshold) {
        if (aiBusy || verifiedModel == null) return;
        final Bitmap source = currentBitmap;
        if (source == null) {
            Toast.makeText(this, "আগে একটি ছবি নিন।", Toast.LENGTH_SHORT).show();
            return;
        }
        android.app.ActivityManager manager = (android.app.ActivityManager) getSystemService(ACTIVITY_SERVICE);
        android.app.ActivityManager.MemoryInfo memory = new android.app.ActivityManager.MemoryInfo();
        Runtime rt = Runtime.getRuntime();
        long headroom = rt.maxMemory() - (rt.totalMemory() - rt.freeMemory());
        if (manager != null) manager.getMemoryInfo(memory);
        if (manager == null || memory.lowMemory || memory.availMem < 320L * 1024 * 1024 || headroom < 48L * 1024 * 1024) {
            tvHint.setText("AI গণনার জন্য এখন পর্যাপ্ত মেমরি নেই। পিন দিয়ে হাতে গণনা করুন।");
            return;
        }
        final Uri model = verifiedModel;
        final int generation = imageGeneration;
        final int category = CocoCountPolicy.categoryId(categoryIndex);
        final String label = CocoCountPolicy.categories()[categoryIndex];
        setAiBusy(true);
        tvHint.setText("এই ডিভাইসেই AI গণনা চলছে…");
        executor.execute(() -> {
            Bitmap reduced = null;
            try (java.io.InputStream input = getContentResolver().openInputStream(model)) {
                int[] size = ScanImageGeometry.resized(source.getWidth(), source.getHeight(), CocoCountPolicy.MAX_SIDE);
                reduced = Bitmap.createScaledBitmap(source, size[0], size[1], true);
                java.nio.ByteBuffer rgb = java.nio.ByteBuffer.allocateDirect(size[0] * size[1] * 3);
                int[] row = new int[size[0]];
                for (int y = 0; y < size[1]; y++) {
                    reduced.getPixels(row, 0, size[0], 0, y, size[0], 1);
                    for (int color : row) {
                        int a = color >>> 24;
                        rgb.put((byte) CocoCountPolicy.compositeWhite((color >>> 16) & 255, a));
                        rgb.put((byte) CocoCountPolicy.compositeWhite((color >>> 8) & 255, a));
                        rgb.put((byte) CocoCountPolicy.compositeWhite(color & 255, a));
                    }
                }
                rgb.flip();
                List<CocoCountPolicy.Hit> hits = LocalCocoDetector.detect(input, rgb, size[0], size[1], category, threshold);
                runOnUiThread(() -> {
                    if (isFinishing() || isDestroyed()) return;
                    setAiBusy(false);
                    if (generation != imageGeneration || source != currentBitmap) return;
                    if (hits.isEmpty()) {
                        tvHint.setText(label + " — নির্ধারিত স্কোরে ফল নেই। আগের পিন রাখা হয়েছে।");
                        return;
                    }
                    new androidx.appcompat.app.AlertDialog.Builder(this).setTitle(label + " · AI পরামর্শ")
                            .setMessage(hits.size() + "টি সম্ভাব্য বস্তু পাওয়া গেছে। নতুন পিন বসালে বর্তমান পিন বদলাবে।")
                            .setNegativeButton("আগের পিন রাখুন", null)
                            .setPositiveButton("AI পিন বসান", (d, n) -> {
                                if (generation != imageGeneration || source != currentBitmap) return;
                                java.util.ArrayList<PointF> pins = new java.util.ArrayList<>();
                                for (CocoCountPolicy.Hit hit : hits) pins.add(new PointF(hit.x, hit.y));
                                countOverlayView.setPins(pins);
                                tvHint.setText(label + ": " + hits.size() + "টি AI পিন। ট্যাপ করে মিলিয়ে নিন।");
                            }).show();
                });
            } catch (java.io.IOException | ai.onnxruntime.OrtException | RuntimeException | LinkageError | OutOfMemoryError ex) {
                runOnUiThread(() -> {
                    if (isFinishing() || isDestroyed()) return;
                    setAiBusy(false);
                    if (generation == imageGeneration) tvHint.setText("AI গণনা হয়নি। মডেল ও মেমরি পরীক্ষা করুন; আগের পিন অক্ষত।");
                });
            } finally {
                if (reduced != null && reduced != source) reduced.recycle();
            }
        });
    }

    private void checkCameraAndLaunch() {
        if (ContextCompat.checkSelfPermission(this, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) {
            launchCamera();
        } else {
            cameraPermLauncher.launch(Manifest.permission.CAMERA);
        }
    }

    private void launchCamera() {
        Intent i = new Intent(this, InAppCameraActivity.class);
        i.putExtra(InAppCameraActivity.EXTRA_SCAN_MODE, "count");
        cameraLauncher.launch(i);
    }

    private void loadImageUri(Uri uri, boolean autoCountAfter) {
        final int generation = ++imageGeneration;
        tvHint.setText("ছবি লোড হচ্ছে...");
        executor.execute(() -> {
            Bitmap bmp = NativeImageUtils.loadBitmapSafe(this, uri, 1800);
            runOnUiThread(() -> {
                if (isFinishing() || isDestroyed() || generation != imageGeneration) return;
                if (bmp == null) {
                    Toast.makeText(this, "ছবি খোলা যায়নি", Toast.LENGTH_SHORT).show();
                    tvHint.setText("ছবি লোড ব্যর্থ হয়েছে");
                    return;
                }
                currentBitmap = bmp;
                tvEmpty.setVisibility(View.GONE);
                countOverlayView.setImage(bmp);
                tvHint.setText("ছবিতে ট্যাপ করে পিন যোগ/বাদ দিন অথবা আকৃতি গণনা চাপুন");
                if (autoCountAfter) {
                    runAutoCount();
                }
            });
        });
    }

    private void runAutoCount() {
        if (currentBitmap == null) {
            Toast.makeText(this, "আগে ক্যামেরা বা গ্যালারি থেকে একটি ছবি নিন!", Toast.LENGTH_SHORT).show();
            return;
        }
        tvHint.setText("✨ OpenCV অবজেক্ট গণনা চলছে...");
        final Bitmap src = currentBitmap;
        final int generation = imageGeneration;
        executor.execute(() -> {
            List<PointF> centroids = NativeImageUtils.countObjectsInBitmap(src);
            runOnUiThread(() -> {
                if (isFinishing() || isDestroyed() || generation != imageGeneration || src != currentBitmap) return;
                countOverlayView.setPins(centroids);
                tvHint.setText("আকৃতি গণনার অনুমান: " + centroids.size() + "টি বস্তু! (ট্যাপ করে সংশোধন করুন)");
                Toast.makeText(this, "🔢 " + centroids.size() + "টি আকৃতির অনুমান পাওয়া গেছে", Toast.LENGTH_SHORT).show();
            });
        });
    }

    private void saveAnnotatedImage() {
        Bitmap annotated = countOverlayView.exportAnnotatedBitmap();
        if (annotated == null) {
            Toast.makeText(this, "আগে একটি ছবি লোড করুন!", Toast.LENGTH_SHORT).show();
            return;
        }
        tvHint.setText("💾 JPG সংরক্ষণ হচ্ছে...");
        executor.execute(() -> {
            try {
                String name = DocumentStore.getDocNamePrefix(this) + "Count_" + countOverlayView.getPinCount()
                        + "_" + System.currentTimeMillis() + ".jpg";
                File saved = NativePdfUtils.saveBitmapImage(this, annotated, name, Bitmap.CompressFormat.JPEG);
                runOnUiThread(() -> {
                    tvHint.setText("✅ সংরক্ষিত: Downloads/camlab/" + name);
                    Toast.makeText(this, "✅ কাউন্ট JPG সংরক্ষিত হয়েছে!", Toast.LENGTH_LONG).show();
                    if (saved != null) {
                        NativePdfUtils.shareFile(this, saved, "image/jpeg");
                    }
                });
            } catch (Exception e) {
                runOnUiThread(() -> Toast.makeText(this, "সংরক্ষণ ব্যর্থ: " + e.getMessage(), Toast.LENGTH_SHORT).show());
            }
        });
    }

    @Override
    protected void onDestroy() {
        super.onDestroy();
        executor.shutdown();
    }
}
