package com.camlab.studio;

import android.Manifest;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.PointF;
import android.graphics.RectF;
import android.net.Uri;
import android.os.Bundle;
import android.view.View;
import android.widget.AdapterView;
import android.widget.ArrayAdapter;
import android.widget.Button;
import android.widget.ImageView;
import android.widget.Spinner;
import android.widget.TextView;
import android.widget.Toast;

import androidx.activity.result.ActivityResultLauncher;
import androidx.activity.result.contract.ActivityResultContracts;
import androidx.appcompat.app.AlertDialog;
import androidx.appcompat.app.AppCompatActivity;
import androidx.core.content.ContextCompat;

import java.io.File;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/** Offline ID document copy: preserve the scans and place them on physically sized paper. */
public class IdCardActivity extends AppCompatActivity {
    private static final int A4_PX_WIDTH = 2480, A4_PX_HEIGHT = 3508; // Approximately 300 DPI.

    private static final class Side {
        Bitmap original, image;
        PointF[] initialQuad;
        ImageView preview;
        TextView label;
        View camera, gallery, crop, rotate, clear, reset;
    }

    private final Side front = new Side(), back = new Side();
    private final ExecutorService executor = Executors.newSingleThreadExecutor();
    private Bitmap sheetBitmap;
    private ImageView ivSheet;
    private TextView tvSheetInfo;
    private Spinner layoutPicker;
    private View refresh, savePdf, saveImg, print;
    private boolean capturingFront = true;
    private boolean busy;
    private int layout = IdCardSheetLayout.BOTH_STACKED;

    private ActivityResultLauncher<Intent> cameraLauncher;
    private ActivityResultLauncher<String> galleryLauncher;
    private ActivityResultLauncher<String> cameraPermLauncher;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_id_card);

        if (savedInstanceState != null) capturingFront = savedInstanceState.getBoolean("capturing_front", true);
        bindSide(front, R.id.iv_id_front, R.id.tv_id_front_label, R.id.btn_id_front_camera,
                R.id.btn_id_front_gallery, R.id.btn_id_autocrop_front, R.id.btn_id_rotate_front,
                R.id.btn_id_clear_front, R.id.btn_id_reset_front);
        bindSide(back, R.id.iv_id_back, R.id.tv_id_back_label, R.id.btn_id_back_camera,
                R.id.btn_id_back_gallery, R.id.btn_id_autocrop_back, R.id.btn_id_rotate_back,
                R.id.btn_id_clear_back, R.id.btn_id_reset_back);
        ivSheet = findViewById(R.id.iv_id_sheet);
        tvSheetInfo = findViewById(R.id.tv_id_sheet_info);
        layoutPicker = findViewById(R.id.spin_id_sheet_layout);
        refresh = findViewById(R.id.btn_id_generate_sheet);
        savePdf = findViewById(R.id.btn_id_save_pdf);
        saveImg = findViewById(R.id.btn_id_save_img);
        print = findViewById(R.id.btn_id_print);

        cameraLauncher = registerForActivityResult(new ActivityResultContracts.StartActivityForResult(), res -> {
            if (res.getResultCode() != RESULT_OK || res.getData() == null || res.getData().getData() == null) return;
            Intent data = res.getData();
            String mode = data.getStringExtra(InAppCameraActivity.EXTRA_SCAN_MODE);
            boolean isFront = "id_front".equals(mode) || (!"id_back".equals(mode) && capturingFront);
            loadUriAsCard(data.getData(), isFront,
                    NativeImageUtils.parseQuad(data.getStringExtra(InAppCameraActivity.EXTRA_SINGLE_QUAD)));
        });
        galleryLauncher = registerForActivityResult(new ActivityResultContracts.GetContent(), uri -> {
            if (uri != null) loadUriAsCard(uri, capturingFront, null);
        });
        cameraPermLauncher = registerForActivityResult(new ActivityResultContracts.RequestPermission(), granted -> {
            if (granted) launchCamera();
            else message("ক্যামেরার অনুমতি দিন অথবা গ্যালারি থেকে ছবি নিন");
        });

        findViewById(R.id.btn_id_back).setOnClickListener(v -> finish());
        setSideActions(front, true);
        setSideActions(back, false);
        refresh.setOnClickListener(v -> generateSheetPreview());
        savePdf.setOnClickListener(v -> exportSheet(true));
        saveImg.setOnClickListener(v -> exportSheet(false));
        print.setOnClickListener(v -> {
            if (sheetBitmap == null || busy) return;
            try {
                NativePdfUtils.printIdCard(this, included(front), included(back), layout);
                message("A4 · Actual size / 100% বেছে নিন। Fit to page বন্ধ রাখুন।");
            } catch (RuntimeException ex) {
                message("প্রিন্ট খোলা যায়নি। A4 PDF সেভ করে প্রিন্ট করুন।");
            }
        });
        ArrayAdapter<String> options = new ArrayAdapter<>(this, android.R.layout.simple_spinner_item, new String[]{
                "সামনে ও পেছনে · উপর-নিচে", "সামনে ও পেছনে · পাশাপাশি", "শুধু সামনের দিক", "শুধু পেছনের দিক"
        });
        options.setDropDownViewResource(android.R.layout.simple_spinner_dropdown_item);
        layoutPicker.setAdapter(options);
        layoutPicker.setOnItemSelectedListener(new AdapterView.OnItemSelectedListener() {
            @Override public void onItemSelected(AdapterView<?> parent, View view, int position, long id) {
                if (layout == position) return;
                layout = position;
                generateSheetPreview();
            }
            @Override public void onNothingSelected(AdapterView<?> parent) {}
        });
        updateControls();

        Intent initial = getIntent();
        if (initial.getData() != null) {
            boolean isFront = !"id_back".equals(initial.getStringExtra(InAppCameraActivity.EXTRA_SCAN_MODE));
            loadUriAsCard(initial.getData(), isFront,
                    NativeImageUtils.parseQuad(initial.getStringExtra(InAppCameraActivity.EXTRA_SINGLE_QUAD)));
        }
    }

    private void bindSide(Side side, int preview, int label, int camera, int gallery,
                          int crop, int rotate, int clear, int reset) {
        side.preview = findViewById(preview);
        side.label = findViewById(label);
        side.camera = findViewById(camera);
        side.gallery = findViewById(gallery);
        side.crop = findViewById(crop);
        side.rotate = findViewById(rotate);
        side.clear = findViewById(clear);
        side.reset = findViewById(reset);
    }

    private void setSideActions(Side side, boolean isFront) {
        side.camera.setOnClickListener(v -> {
            capturingFront = isFront;
            if (ContextCompat.checkSelfPermission(this, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED)
                launchCamera();
            else cameraPermLauncher.launch(Manifest.permission.CAMERA);
        });
        side.gallery.setOnClickListener(v -> {
            capturingFront = isFront;
            galleryLauncher.launch("image/*");
        });
        side.crop.setOnClickListener(v -> chooseCrop(side));
        side.rotate.setOnClickListener(v -> {
            Bitmap input = side.image;
            if (input != null && !busy) editSide(side, () -> NativeImageUtils.rotateBitmap(input, 90f));
        });
        side.clear.setOnClickListener(v -> new AlertDialog.Builder(this)
                .setTitle(isFront ? "সামনের ছবি সরাবেন?" : "পেছনের ছবি সরাবেন?")
                .setMessage("শুধু এই শিট থেকে সরবে। ফোনের আসল ছবি বদলাবে না।")
                .setNegativeButton("বাতিল", null)
                .setPositiveButton("সরান", (dialog, which) -> {
                    side.original = side.image = null;
                    side.initialQuad = null;
                    side.preview.setImageDrawable(null);
                    generateSheetPreview();
                })
                .show());
        side.reset.setOnClickListener(v -> {
            if (side.original != null) {
                side.image = side.original;
                side.preview.setImageBitmap(side.image);
                generateSheetPreview();
            }
        });
        side.preview.setOnClickListener(v -> {
            if (side.image == null || busy) return;
            ImageView larger = new ImageView(this);
            larger.setAdjustViewBounds(true);
            larger.setScaleType(ImageView.ScaleType.FIT_CENTER);
            larger.setImageBitmap(side.image);
            new AlertDialog.Builder(this).setTitle(isFront ? "সামনের দিক" : "পেছনের দিক")
                    .setView(larger).setPositiveButton("বন্ধ", null).show();
        });
    }

    private void launchCamera() {
        Intent intent = new Intent(this, InAppCameraActivity.class);
        intent.putExtra(InAppCameraActivity.EXTRA_SCAN_MODE, capturingFront ? "id_front" : "id_back");
        cameraLauncher.launch(intent);
    }

    private void loadUriAsCard(Uri uri, boolean isFront, PointF[] hint) {
        if (busy) return;
        Side side = isFront ? front : back;
        setBusy(true, "ছবি লোড হচ্ছে…");
        executor.execute(() -> {
            Bitmap bmp = null;
            try {
                bmp = NativeImageUtils.loadBitmapSafe(getApplicationContext(), uri, 2200);
            } catch (RuntimeException ignored) { /* Keep the previously imported side on failure. */ }
            final Bitmap loaded = bmp;
            runOnUiThread(() -> {
                if (closed()) return;
                busy = false;
                if (loaded == null) {
                    restoreSheetStatus();
                    message("ছবি খোলা যায়নি");
                    updateControls();
                    return;
                }
                // No color enhancement, masking, content replacement, or automatic cropping.
                side.original = side.image = loaded;
                side.initialQuad = hint;
                side.preview.setImageBitmap(loaded);
                generateSheetPreview();
            });
        });
    }

    private void chooseCrop(Side side) {
        if (side.image == null || busy) return;
        new AlertDialog.Builder(this).setTitle("কার্ড ক্রপ করুন")
                .setItems(new String[]{"চার কোণ নিজে ঠিক করুন", "অটো ক্রপ"}, (dialog, which) -> {
                    Bitmap input = side.image;
                    if (which == 0) openCropPreview(side, input);
                    else {
                        PointF[] hint = input == side.original ? side.initialQuad : null;
                        editSide(side, () -> NativeImageUtils.autoPerspectiveCropDocWithHint(input, hint));
                    }
                }).show();
    }

    private void openCropPreview(Side side, Bitmap input) {
        CornerCropView crop = new CornerCropView(this);
        crop.setMinimumHeight(Math.round(330 * getResources().getDisplayMetrics().density));
        crop.setBackgroundColor(Color.parseColor("#EDF3F0"));
        PointF[] hint = input == side.original ? side.initialQuad : null;
        crop.setImageAndCorners(input, hint);
        if (hint == null) crop.setFullImage();
        new AlertDialog.Builder(this).setTitle("শুধু কার্ডের চার কোণ ধরুন")
                .setView(crop)
                .setNegativeButton("বাতিল", null)
                .setPositiveButton("প্রয়োগ", (dialog, which) -> {
                    if (!crop.isFullImage()) {
                        PointF[] corners = crop.getNormalizedCorners();
                        editSide(side, () -> NativeImageUtils.perspectiveCropWithQuad(input, corners));
                    }
                }).show();
    }

    private interface CardEdit {
        Bitmap apply();
    }

    private void editSide(Side side, CardEdit change) {
        if (busy) return;
        setBusy(true, "কার্ড প্রস্তুত হচ্ছে…");
        Bitmap before = side.image;
        executor.execute(() -> {
            Bitmap edited = null;
            try {
                edited = change.apply();
            } catch (RuntimeException ignored) { /* Preserve the last usable preview. */ }
            Bitmap result = edited;
            runOnUiThread(() -> {
                if (closed()) return;
                busy = false;
                if (result == null || result == before) {
                    restoreSheetStatus();
                    message("ছবি বদলায়নি। প্রয়োজনে চার কোণ নিজে ঠিক করুন।");
                    updateControls();
                    return;
                }
                side.image = result;
                side.preview.setImageBitmap(side.image);
                generateSheetPreview();
            });
        });
    }

    private Bitmap included(Side side) {
        return IdCardSheetLayout.includes(side == front, layout) ? side.image : null;
    }

    private void generateSheetPreview() {
        if (busy) return;
        final Bitmap f = included(front), b = included(back);
        final int mode = layout;
        sheetBitmap = null;
        ivSheet.setImageDrawable(null);
        if (f == null && b == null) {
            restoreSheetStatus();
            updateControls();
            return;
        }

        setBusy(true, "A4 প্রিভিউ তৈরি হচ্ছে…");
        executor.execute(() -> {
            Bitmap output = null;
            try {
                output = Bitmap.createBitmap(A4_PX_WIDTH, A4_PX_HEIGHT, Bitmap.Config.ARGB_8888);
                Canvas canvas = new Canvas(output);
                canvas.drawColor(Color.WHITE);
                Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);
                if (f != null) drawCard(canvas, f, IdCardSheetLayout.slot(true, mode, b != null), paint);
                if (b != null) drawCard(canvas, b, IdCardSheetLayout.slot(false, mode, f != null), paint);
            } catch (RuntimeException ignored) {
                output = null;
            }
            final Bitmap rendered = output;
            runOnUiThread(() -> {
                if (closed()) return;
                busy = false;
                if (layout != mode) {
                    generateSheetPreview();
                    return;
                }
                sheetBitmap = rendered;
                ivSheet.setImageBitmap(rendered);
                restoreSheetStatus();
                if (rendered == null) message("A4 প্রিভিউ তৈরি হয়নি");
                updateControls();
            });
        });
    }

    private void drawCard(Canvas canvas, Bitmap img, IdCardSheetLayout.Box slot, Paint paint) {
        IdCardSheetLayout.Box box = IdCardSheetLayout.fit(slot, img.getWidth(), img.getHeight());
        float pxX = A4_PX_WIDTH / IdCardSheetLayout.A4_WIDTH_MM;
        float pxY = A4_PX_HEIGHT / IdCardSheetLayout.A4_HEIGHT_MM;
        canvas.drawBitmap(img, null, new RectF(box.x * pxX, box.y * pxY,
                (box.x + box.width) * pxX, (box.y + box.height) * pxY), paint);
    }

    private void exportSheet(boolean pdf) {
        final Bitmap output = sheetBitmap;
        if (output == null || busy) return;
        final Bitmap f = included(front), b = included(back);
        final int mode = layout;
        setBusy(true, pdf ? "PDF সংরক্ষণ হচ্ছে…" : "JPG সংরক্ষণ হচ্ছে…");
        executor.execute(() -> {
            try {
                String name = "CamLab_ID_" + System.currentTimeMillis() + (pdf ? ".pdf" : ".jpg");
                File saved = pdf
                        ? NativePdfUtils.saveIdCardPdf(getApplicationContext(), f, b, mode, name)
                        : NativePdfUtils.saveBitmapImage(getApplicationContext(), output, name, Bitmap.CompressFormat.JPEG);
                if (saved == null) throw new IllegalStateException("No file");
                runOnUiThread(() -> {
                    if (closed()) return;
                    busy = false;
                    restoreSheetStatus();
                    updateControls();
                    message(pdf ? "A4 PDF সংরক্ষিত — Actual size / 100% এ প্রিন্ট করুন" : "JPG সংরক্ষিত");
                    NativePdfUtils.shareFile(this, saved, pdf ? "application/pdf" : "image/jpeg");
                });
            } catch (Exception e) {
                runOnUiThread(() -> {
                    if (closed()) return;
                    busy = false;
                    restoreSheetStatus();
                    updateControls();
                    message("ফাইল সংরক্ষণ করা যায়নি");
                });
            }
        });
    }

    private void setBusy(boolean active, String status) {
        busy = active;
        tvSheetInfo.setText(status);
        updateControls();
    }

    private void restoreSheetStatus() {
        if (sheetBitmap == null) tvSheetInfo.setText("এই লেআউটের জন্য অন্তত এক পাশের ছবি যোগ করুন");
        else {
            int count = (included(front) == null ? 0 : 1) + (included(back) == null ? 0 : 1);
            tvSheetInfo.setText("A4 · " + count + " পাশ · কার্ডের জায়গা ৮৫.৬০ × ৫৩.৯৮ মিমি · ছবি না টেনে বসানো হয়");
        }
    }

    private void updateControls() {
        updateSideControls(front, "সামনের দিক");
        updateSideControls(back, "পেছনের দিক");
        boolean canExport = !busy && sheetBitmap != null;
        for (View button : new View[]{savePdf, saveImg, print}) {
            button.setEnabled(canExport);
            button.setAlpha(canExport ? 1f : .45f);
        }
        refresh.setEnabled(!busy && (included(front) != null || included(back) != null));
        layoutPicker.setEnabled(!busy);
    }

    private void updateSideControls(Side side, String title) {
        boolean hasImage = side.image != null;
        side.label.setText(title + (hasImage ? " · ছবি যোগ করা হয়েছে" : " · ছবি নেই"));
        side.camera.setEnabled(!busy);
        side.gallery.setEnabled(!busy);
        for (View button : new View[]{side.crop, side.rotate, side.clear, side.reset}) {
            button.setEnabled(hasImage && !busy && (button != side.reset || side.original != side.image));
            button.setAlpha(button.isEnabled() ? 1f : .42f);
        }
        side.preview.setContentDescription(title + (hasImage ? " বড় করে দেখুন" : " খালি"));
        side.preview.setEnabled(hasImage && !busy);
    }

    private boolean closed() { return isFinishing() || isDestroyed(); }
    private void message(String text) { Toast.makeText(this, text, Toast.LENGTH_LONG).show(); }

    @Override
    protected void onSaveInstanceState(Bundle state) {
        state.putBoolean("capturing_front", capturingFront);
        super.onSaveInstanceState(state);
    }

    @Override
    protected void onDestroy() {
        super.onDestroy();
        executor.shutdown();
    }
}
