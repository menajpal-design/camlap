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
        tvHint.setText("ছবি লোড হচ্ছে...");
        executor.execute(() -> {
            Bitmap bmp = NativeImageUtils.loadBitmapSafe(this, uri, 1800);
            runOnUiThread(() -> {
                if (bmp == null) {
                    Toast.makeText(this, "ছবি খোলা যায়নি", Toast.LENGTH_SHORT).show();
                    tvHint.setText("ছবি লোড ব্যর্থ হয়েছে");
                    return;
                }
                currentBitmap = bmp;
                tvEmpty.setVisibility(View.GONE);
                countOverlayView.setImage(bmp);
                tvHint.setText("ছবিতে ট্যাপ করে পিন যোগ/বাদ দিন অথবা ✨ অটো কাউন্ট চাপুন");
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
        executor.execute(() -> {
            List<PointF> centroids = NativeImageUtils.countObjectsInBitmap(src);
            runOnUiThread(() -> {
                countOverlayView.setPins(centroids);
                tvHint.setText("✅ অটো কাউন্ট সম্পন্ন: " + centroids.size() + "টি বস্তু! (ট্যাপ করে সংশোধন করুন)");
                Toast.makeText(this, "🔢 " + centroids.size() + "টি বস্তু শনাক্ত হয়েছে!", Toast.LENGTH_SHORT).show();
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
