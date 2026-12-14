package com.camlab.studio;

import android.Manifest;
import android.annotation.SuppressLint;
import android.content.Intent;
import android.content.SharedPreferences;
import androidx.appcompat.app.AlertDialog;
import android.content.pm.PackageManager;
import android.graphics.Bitmap;
import android.graphics.Color;
import android.net.Uri;
import android.os.Bundle;
import android.view.MotionEvent;
import android.view.View;
import android.widget.AdapterView;
import android.widget.ArrayAdapter;
import android.widget.Button;
import android.widget.EditText;
import android.widget.ImageView;
import android.widget.Spinner;
import android.widget.TextView;
import android.widget.Toast;

import androidx.activity.result.ActivityResultLauncher;
import androidx.activity.result.contract.ActivityResultContracts;
import androidx.appcompat.app.AppCompatActivity;
import androidx.core.content.ContextCompat;

import java.io.File;
import java.util.Locale;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public class PassportStudioActivity extends AppCompatActivity {

    private Bitmap rawBitmap;
    private Bitmap cutoutBitmap;
    private NativeImageUtils.PortraitInfo portraitInfo;
    private Bitmap croppedBitmap;
    private PassportSheetLayout renderedLayout;
    private volatile int renderGeneration;
    private int loadGeneration;
    private boolean loading;

    private float userZoom = 1.0f;
    private float panX = 0f;
    private float panY = 0f;
    private int suitMode = 0; // 0=None, 1=Black Suit, 2=Navy Suit, 3=Womens Blazer
    private int bgColor = Color.WHITE;
    private boolean replaceBgEnabled = false;

    // Single Passport Photo Custom Dimensions & Orientation
    private float photoMmW = PassportSheetLayout.FOUR_PHOTO_W;
    private float photoMmH = PassportSheetLayout.FOUR_PHOTO_H;
    private boolean photoLandscape = false;

    // Main Sheet Custom Dimensions, Orientation & Tile Rotation
    private float sheetMmW = 297f;
    private float sheetMmH = 210f;
    private boolean sheetLandscape = true;
    private boolean tileLandscapeOnSheet = false;

    private int photosPerRow = 4;
    private float sheetMargin = PassportSheetLayout.MARGIN;
    private float sheetGap = PassportSheetLayout.GAP;
    private boolean sheetCutMarks = true;
    private int rowsCount = 1; // 0 = full sheet

    private ImageView ivSingle;
    private ImageView ivA4Preview;
    private TextView tvAiStatus;
    private TextView tvAttire;
    private TextView tvSheetSummary;
    private EditText etPhotoW, etPhotoH, etSheetW, etSheetH;
    private Spinner spPerRow, spRows, spPhotoPreset, spSheetPaper;
    private SharedPreferences lastSize;

    private Button btnGenderMale, btnGenderFemale;
    private Button btnPhotoPortrait, btnPhotoLandscape;
    private Button btnSuitNone, btnSuitBlack, btnSuitNavy, btnSuitFemale;
    private Button btnBgWhite, btnBgSky, btnBgBlue, btnBgToggle;
    private Button btnSheetPortrait, btnSheetLandscape;
    private Button btnTileUpright, btnTileLandscape;



    private final ExecutorService executor = Executors.newSingleThreadExecutor();

    private ActivityResultLauncher<Intent> cameraLauncher;
    private ActivityResultLauncher<String> galleryLauncher;
    private ActivityResultLauncher<String> cameraPermLauncher;
    private ActivityResultLauncher<String> savePassportPng, savePassportJpeg;
    private PassportImageFile.Result pendingSingle;
    private boolean singleExportBusy;

    @SuppressLint("ClickableViewAccessibility")
    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_passport_studio);
        lastSize = getSharedPreferences("id_photo_size", MODE_PRIVATE);
        savePassportPng = registerForActivityResult(new ActivityResultContracts.CreateDocument("image/png"),
                this::writeSingleDestination);
        savePassportJpeg = registerForActivityResult(new ActivityResultContracts.CreateDocument("image/jpeg"),
                this::writeSingleDestination);

        ivSingle = findViewById(R.id.iv_pp_single);
        ivA4Preview = findViewById(R.id.iv_a4_preview);
        tvAiStatus = findViewById(R.id.tv_pp_ai_status);
        tvAttire = findViewById(R.id.tv_pp_attire);
        tvSheetSummary = findViewById(R.id.tv_sheet_summary);

        etPhotoW = findViewById(R.id.et_photo_w_mm);
        etPhotoH = findViewById(R.id.et_photo_h_mm);
        etSheetW = findViewById(R.id.et_sheet_w_mm);
        etSheetH = findViewById(R.id.et_sheet_h_mm);

        btnGenderMale = findViewById(R.id.btn_gender_male);
        btnGenderFemale = findViewById(R.id.btn_gender_female);
        btnPhotoPortrait = findViewById(R.id.btn_photo_portrait);
        btnPhotoLandscape = findViewById(R.id.btn_photo_landscape);
        btnSuitNone = findViewById(R.id.btn_suit_none);
        btnSuitBlack = findViewById(R.id.btn_suit_black);
        btnSuitNavy = findViewById(R.id.btn_suit_navy);
        btnSuitFemale = findViewById(R.id.btn_suit_female);
        btnBgWhite = findViewById(R.id.btn_bg_white);
        btnBgSky = findViewById(R.id.btn_bg_sky);
        btnBgBlue = findViewById(R.id.btn_bg_blue);
        btnBgToggle = findViewById(R.id.btn_bg_toggle);
        btnSheetPortrait = findViewById(R.id.btn_sheet_portrait);
        btnSheetLandscape = findViewById(R.id.btn_sheet_landscape);
        btnTileUpright = findViewById(R.id.btn_tile_upright);
        btnTileLandscape = findViewById(R.id.btn_tile_landscape);
        spPerRow = findViewById(R.id.sp_per_row);

        cameraLauncher = registerForActivityResult(new ActivityResultContracts.StartActivityForResult(), res -> {
            if (res.getResultCode() == RESULT_OK && res.getData() != null && res.getData().getData() != null) {
                loadPortraitUri(res.getData().getData());
            }
        });
        galleryLauncher = registerForActivityResult(new ActivityResultContracts.GetContent(), uri -> {
            if (uri != null) loadPortraitUri(uri);
        });
        cameraPermLauncher = registerForActivityResult(new ActivityResultContracts.RequestPermission(), granted -> {
            if (granted) launchCamera();
            else Toast.makeText(this, "ক্যামেরা পারমিশন প্রয়োজন!", Toast.LENGTH_SHORT).show();
        });

        findViewById(R.id.btn_pp_back).setOnClickListener(v -> finish());
        findViewById(R.id.btn_pp_camera).setOnClickListener(v -> checkCameraAndLaunch());
        findViewById(R.id.btn_pp_gallery).setOnClickListener(v -> galleryLauncher.launch("image/*"));

        // Touch drag pan on single photo
        final float[] lastTouch = new float[2];
        ivSingle.setOnTouchListener((v, event) -> {
            if (rawBitmap == null) return false;
            if (event.getAction() == MotionEvent.ACTION_DOWN) {
                v.getParent().requestDisallowInterceptTouchEvent(true);
                lastTouch[0] = event.getX();
                lastTouch[1] = event.getY();
                return true;
            } else if (event.getAction() == MotionEvent.ACTION_MOVE) {
                panX += (event.getX() - lastTouch[0]) * 1.6f;
                panY += (event.getY() - lastTouch[1]) * 1.6f;
                lastTouch[0] = event.getX();
                lastTouch[1] = event.getY();
                reRenderPassport();
                return true;
            } else if (event.getAction() == MotionEvent.ACTION_UP || event.getAction() == MotionEvent.ACTION_CANCEL) {
                v.getParent().requestDisallowInterceptTouchEvent(false);
            }
            return false;
        });

        btnGenderMale.setOnClickListener(v -> {
            if (portraitInfo != null) {
                portraitInfo.isFemale = false;
                portraitInfo.genderLabelBn = "ছেলে / পুরুষ";
                if (suitMode == 3) suitMode = 1;
                updateAiTexts();
            }
            updateControlHighlights();
            reRenderPassport();
        });
        btnGenderFemale.setOnClickListener(v -> {
            if (portraitInfo != null) {
                portraitInfo.isFemale = true;
                portraitInfo.genderLabelBn = "মেয়ে / নারী";
                if (suitMode == 1 || suitMode == 2) suitMode = 3;
                updateAiTexts();
            }
            updateControlHighlights();
            reRenderPassport();
        });

        findViewById(R.id.btn_pp_rotate).setOnClickListener(v -> {
            if (rawBitmap == null || loading) return;
            Bitmap source = rawBitmap;
            preparePhoto(() -> NativeImageUtils.rotateBitmap(source, 90f), false);
        });

        findViewById(R.id.btn_pp_zoom_in).setOnClickListener(v -> {
            userZoom = Math.min(2.4f, userZoom + 0.08f);
            reRenderPassport();
        });
        findViewById(R.id.btn_pp_zoom_out).setOnClickListener(v -> {
            userZoom = Math.max(0.50f, userZoom - 0.08f);
            reRenderPassport();
        });

        // Single Photo Orientation & Custom Size
        btnPhotoPortrait.setOnClickListener(v -> setSinglePhotoOrientation(false));
        btnPhotoLandscape.setOnClickListener(v -> setSinglePhotoOrientation(true));
        findViewById(R.id.btn_apply_photo_mm).setOnClickListener(v -> applyCustomPhotoMm());

        btnSuitNone.setOnClickListener(v -> { suitMode = 0; updateControlHighlights(); reRenderPassport(); });
        btnSuitBlack.setOnClickListener(v -> { suitMode = 1; updateControlHighlights(); reRenderPassport(); });
        btnSuitNavy.setOnClickListener(v -> { suitMode = 2; updateControlHighlights(); reRenderPassport(); });
        btnSuitFemale.setOnClickListener(v -> { suitMode = 3; updateControlHighlights(); reRenderPassport(); });

        btnBgWhite.setOnClickListener(v -> chooseBackground(Color.WHITE));
        btnBgSky.setOnClickListener(v -> chooseBackground(Color.parseColor("#38BDF8")));
        btnBgBlue.setOnClickListener(v -> chooseBackground(Color.parseColor("#1D4ED8")));
        btnBgToggle.setOnClickListener(v -> {
            replaceBgEnabled = false;
            suitMode = 0;
            updateAiTexts();
            updateControlHighlights();
            reRenderPassport();
        });
        findViewById(R.id.btn_bg_custom).setOnClickListener(v -> pickColor());
        findViewById(R.id.btn_pp_sheet_spacing).setOnClickListener(v -> chooseSheetSpacing());
        findViewById(R.id.btn_pp_four_a4).setOnClickListener(v -> applyFourA4());
        findViewById(R.id.btn_pp_last_size).setOnClickListener(v -> restoreLastSize());

        btnSheetPortrait.setOnClickListener(v -> setSheetOrientation(false));
        btnSheetLandscape.setOnClickListener(v -> setSheetOrientation(true));
        findViewById(R.id.btn_apply_sheet_mm).setOnClickListener(v -> applyCustomSheetMm());

        btnTileUpright.setOnClickListener(v -> setTileRotation(false));
        btnTileLandscape.setOnClickListener(v -> setTileRotation(true));

        setupSpinners();
        syncInputs();
        updateControlHighlights();

        findViewById(R.id.btn_pp_save_single).setOnClickListener(v -> saveSinglePhoto());
        findViewById(R.id.btn_pp_save_pdf).setOnClickListener(v -> saveA4Pdf());
        findViewById(R.id.btn_pp_print).setOnClickListener(v -> printA4Sheet());
        refreshActionAvailability();
        if (savedInstanceState == null && getIntent().getData() != null) {
            loadPortraitUri(getIntent().getData());
        }
    }

    private void setChipActive(Button btn, boolean active) {
        if (btn == null) return;
        btn.setBackgroundResource(active ? R.drawable.bg_chip : R.drawable.bg_btn_outline);
        btn.setTextColor(active ? Color.parseColor("#00896C") : Color.parseColor("#0F172A"));
    }

    private void updateControlHighlights() {
        boolean isFemale = portraitInfo != null && portraitInfo.isFemale;
        setChipActive(btnGenderMale, !isFemale);
        setChipActive(btnGenderFemale, isFemale);

        setChipActive(btnPhotoPortrait, !photoLandscape);
        setChipActive(btnPhotoLandscape, photoLandscape);

        setChipActive(btnSuitNone, suitMode == 0);
        setChipActive(btnSuitBlack, suitMode == 1);
        setChipActive(btnSuitNavy, suitMode == 2);
        setChipActive(btnSuitFemale, suitMode == 3);
        // Background-only mode and synthetic clothing cannot be applied together.
        for (View suit : new View[]{btnSuitBlack, btnSuitNavy, btnSuitFemale}) {
            suit.setEnabled(!replaceBgEnabled);
            suit.setAlpha(replaceBgEnabled ? .45f : 1f);
        }

        setChipActive(btnBgWhite, replaceBgEnabled && bgColor == Color.WHITE);
        setChipActive(btnBgSky, replaceBgEnabled && bgColor == Color.parseColor("#38BDF8"));
        setChipActive(btnBgBlue, replaceBgEnabled && bgColor == Color.parseColor("#1D4ED8"));
        setChipActive(btnBgToggle, !replaceBgEnabled);
        Button custom = findViewById(R.id.btn_bg_custom);
        setChipActive(custom, replaceBgEnabled && bgColor != Color.WHITE
                && bgColor != 0xff38bdf8 && bgColor != 0xff1d4ed8);

        setChipActive(btnSheetPortrait, !sheetLandscape);
        setChipActive(btnSheetLandscape, sheetLandscape);

        setChipActive(btnTileUpright, !tileLandscapeOnSheet);
        setChipActive(btnTileLandscape, tileLandscapeOnSheet);
    }

    private void syncInputs() {
        etPhotoW.setText(fmtMm(photoMmW));
        etPhotoH.setText(fmtMm(photoMmH));
        etSheetW.setText(fmtMm(sheetMmW));
        etSheetH.setText(fmtMm(sheetMmH));
        updateSheetSummary();
    }

    private String fmtMm(float v) {
        if (Math.abs(v - Math.round(v)) < 0.05f) return String.valueOf(Math.round(v));
        return String.format(Locale.US, "%.3f", v).replaceFirst("0+$", "").replaceFirst("\\.$", "");
    }

    private void updateSheetSummary() {
        String pOr = tileLandscapeOnSheet ? "শিটে ল্যান্ডস্কিপ (৯০°)" : (photoLandscape ? "ল্যান্ডস্কিপ" : "সোজা");
        String sOr = sheetLandscape ? "ল্যান্ডস্কিপ" : "সোজা";
        PassportSheetLayout layout = currentLayout();
        tvSheetSummary.setText("পেজ: " + fmtMm(sheetMmW) + " × " + fmtMm(sheetMmH) + " mm (" + sOr
                + ") • ছবি: " + fmtMm(layout.tileW) + " × " + fmtMm(layout.tileH) + " mm (" + pOr
                + ")\n" + (layout.rows == 0 ? "এই মাপে ছবি ধরবে না। কপি/সারি কমান বা বড় পেজ নিন।"
                        : photosPerRow + "টি/সারি × " + layout.rows + " সারি • প্রিন্ট: Actual size / 100%"));
    }

    private void setSinglePhotoOrientation(boolean landscape) {
        float minD = Math.min(photoMmW, photoMmH);
        float maxD = Math.max(photoMmW, photoMmH);
        photoLandscape = landscape;
        if (Math.abs(minD - maxD) >= 0.5f) {
            photoMmW = landscape ? maxD : minD;
            photoMmH = landscape ? minD : maxD;
        }
        syncInputs();
        updateControlHighlights();
        reRenderPassport();
    }

    private void applyCustomPhotoMm() {
        try {
            float w = Float.parseFloat(etPhotoW.getText().toString().trim());
            float h = Float.parseFloat(etPhotoH.getText().toString().trim());
            if (!Float.isFinite(w) || !Float.isFinite(h)) throw new NumberFormatException();
            spPhotoPreset.setSelection(5);
            photoMmW = Math.max(12f, Math.min(250f, w));
            photoMmH = Math.max(12f, Math.min(250f, h));
            photoLandscape = photoMmW > photoMmH;
            syncInputs();
            updateControlHighlights();
            reRenderPassport();
        } catch (Exception e) {
            Toast.makeText(this, "সঠিক mm সংখ্যা লিখুন (যেমন 35 এবং 45)", Toast.LENGTH_SHORT).show();
        }
    }

    private void setSheetOrientation(boolean landscape) {
        float minD = Math.min(sheetMmW, sheetMmH);
        float maxD = Math.max(sheetMmW, sheetMmH);
        sheetLandscape = landscape;
        if (Math.abs(minD - maxD) >= 0.5f) {
            sheetMmW = landscape ? maxD : minD;
            sheetMmH = landscape ? minD : maxD;
        }
        syncInputs();
        updateControlHighlights();
        reRenderSheetOnly();
    }

    private void applyCustomSheetMm() {
        try {
            float w = Float.parseFloat(etSheetW.getText().toString().trim());
            float h = Float.parseFloat(etSheetH.getText().toString().trim());
            if (!Float.isFinite(w) || !Float.isFinite(h)) throw new NumberFormatException();
            spSheetPaper.setSelection(4);
            sheetMmW = Math.max(40f, Math.min(600f, w));
            sheetMmH = Math.max(40f, Math.min(600f, h));
            sheetLandscape = sheetMmW > sheetMmH;
            syncInputs();
            updateControlHighlights();
            reRenderSheetOnly();
        } catch (Exception e) {
            Toast.makeText(this, "সঠিক পেজ mm সংখ্যা লিখুন (যেমন 210 এবং 297)", Toast.LENGTH_SHORT).show();
        }
    }

    private void setupSpinners() {
        spPhotoPreset = findViewById(R.id.sp_photo_preset);
        String[] photoItems = new String[]{
                "35×45 mm (স্ট্যান্ডার্ড পাসপোর্ট)",
                "40×50 mm (পাসপোর্ট লার্জ)",
                "30×40 mm (স্ট্যাম্প / স্কুল)",
                "51×51 mm (US ভিসা 2×2\")",
                "১.৪৮ × ১.৯৮ ইঞ্চি (পাসপোর্ট)",
                "Custom (নিজস্ব mm)"
        };
        spPhotoPreset.setAdapter(new ArrayAdapter<>(this, android.R.layout.simple_spinner_dropdown_item, photoItems));
        spPhotoPreset.setSelection(4);
        spPhotoPreset.setOnItemSelectedListener(new AdapterView.OnItemSelectedListener() {
            @Override public void onItemSelected(AdapterView<?> parent, View view, int pos, long id) {
                if (pos == 5) return;
                float[][] dims = {{35f, 45f}, {40f, 50f}, {30f, 40f}, {51f, 51f}, {PassportSheetLayout.FOUR_PHOTO_W, PassportSheetLayout.FOUR_PHOTO_H}};
                float baseW = dims[pos][0], baseH = dims[pos][1];
                if (photoLandscape && baseW != baseH) {
                    photoMmW = Math.max(baseW, baseH);
                    photoMmH = Math.min(baseW, baseH);
                } else {
                    photoMmW = baseW;
                    photoMmH = baseH;
                }
                syncInputs();
                updateControlHighlights();
                reRenderPassport();
            }
            @Override public void onNothingSelected(AdapterView<?> parent) {}
        });

        spSheetPaper = findViewById(R.id.sp_sheet_paper);
        String[] paperItems = new String[]{
                "A4 পেপার (210 × 297 mm)",
                "4×6 ফটো পেপার (102 × 152 mm)",
                "5×7 ফটো পেপার (127 × 178 mm)",
                "Legal পেপার (216 × 356 mm)",
                "Custom (কাস্টম পেজ mm)"
        };
        spSheetPaper.setAdapter(new ArrayAdapter<>(this, android.R.layout.simple_spinner_dropdown_item, paperItems));
        spSheetPaper.setSelection(0);
        spSheetPaper.setOnItemSelectedListener(new AdapterView.OnItemSelectedListener() {
            @Override public void onItemSelected(AdapterView<?> parent, View view, int pos, long id) {
                if (pos == 4) return;
                float[][] papers = {{210f, 297f}, {101.6f, 152.4f}, {127f, 177.8f}, {215.9f, 355.6f}};
                float pW = papers[pos][0], pH = papers[pos][1];
                sheetMmW = sheetLandscape ? Math.max(pW, pH) : Math.min(pW, pH);
                sheetMmH = sheetLandscape ? Math.min(pW, pH) : Math.max(pW, pH);
                syncInputs();
                updateControlHighlights();
                reRenderSheetOnly();
            }
            @Override public void onNothingSelected(AdapterView<?> parent) {}
        });

        spPerRow = findViewById(R.id.sp_per_row);
        String[] perRowItems = new String[]{"২ টি", "৩ টি", "৪ টি", "৫ টি", "৬ টি", "৭ টি", "৮ টি"};
        ArrayAdapter<String> rowAdapter = new ArrayAdapter<>(this, android.R.layout.simple_spinner_dropdown_item, perRowItems);
        spPerRow.setAdapter(rowAdapter);
        spPerRow.setSelection(photosPerRow - 2);
        spPerRow.setOnItemSelectedListener(new AdapterView.OnItemSelectedListener() {
            @Override public void onItemSelected(AdapterView<?> parent, View view, int pos, long id) {
                photosPerRow = pos + 2;
                reRenderSheetOnly();
            }
            @Override public void onNothingSelected(AdapterView<?> parent) {}
        });

        spRows = findViewById(R.id.sp_rows);
        String[] rowsItems = new String[]{"১ সারি", "২ সারি", "৩ সারি", "৪ সারি", "৫ সারি", "পুরো পেজ পূর্ণ"};
        ArrayAdapter<String> rowsAdapter = new ArrayAdapter<>(this, android.R.layout.simple_spinner_dropdown_item, rowsItems);
        spRows.setAdapter(rowsAdapter);
        spRows.setSelection(rowsCount == 0 ? 5 : rowsCount - 1);
        spRows.setOnItemSelectedListener(new AdapterView.OnItemSelectedListener() {
            @Override public void onItemSelected(AdapterView<?> parent, View view, int pos, long id) {
                rowsCount = (pos == 5) ? 0 : (pos + 1);
                reRenderSheetOnly();
            }
            @Override public void onNothingSelected(AdapterView<?> parent) {}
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
        Intent intent = new Intent(this, InAppCameraActivity.class);
        intent.putExtra(InAppCameraActivity.EXTRA_SCAN_MODE, "passport");
        cameraLauncher.launch(intent);
    }

    private void loadPortraitUri(Uri uri) {
        preparePhoto(() -> NativeImageUtils.loadBitmapSafe(this, uri, 1600), true);
    }

    private void preparePhoto(java.util.function.Supplier<Bitmap> decoder, boolean newPhoto) {
        final int generation = ++loadGeneration;
        loading = true;
        renderGeneration++;
        renderedLayout = null;
        refreshActionAvailability();
        tvAiStatus.setText("ছবি ও ব্যাকগ্রাউন্ড পরীক্ষা হচ্ছে…");
        executor.execute(() -> {
            Bitmap loaded = null;
            NativeImageUtils.PortraitInfo info = null;
            Bitmap cut = null;
            try {
                loaded = decoder.get();
                if (loaded != null) {
                    info = NativeImageUtils.analyzePortrait(loaded);
                    cut = NativeImageUtils.extractPassportCutout(loaded, info);
                }
            } catch (RuntimeException ignored) {}
            Bitmap original = loaded, mask = cut;
            NativeImageUtils.PortraitInfo analyzed = info;
            runOnUiThread(() -> {
                if (isDestroyed() || generation != loadGeneration) return;
                loading = false;
                if (original == null || analyzed == null) {
                    tvAiStatus.setText("ছবি খুলতে পারিনি। ক্যামেরা বা গ্যালারি থেকে আবার নিন।");
                    reRenderPassport();
                    return;
                }
                rawBitmap = original;
                cutoutBitmap = mask;
                portraitInfo = analyzed;
                if (newPhoto) {
                    userZoom = 1f;
                    suitMode = 0;
                    replaceBgEnabled = false;
                }
                panX = panY = 0f;
                if (mask == null) replaceBgEnabled = false;
                updateAiTexts();
                updateControlHighlights();
                reRenderPassport();
            });
        });
    }

    private void updateAiTexts() {
        if (portraitInfo == null) return;
        String faceTxt = portraitInfo.faceDetected
                ? "✓ হিউমান ও মুখ শনাক্ত"
                : (portraitInfo.humanDetected ? "✓ মানুষ শনাক্ত (অটো-ফ্রেম)" : "⚠️ মানুষ পাওয়া যায়নি (ম্যানুয়াল)");
        if (portraitInfo.faceCount > 1) faceTxt = "⚠️ একাধিক মুখ পাওয়া গেছে";
        tvAiStatus.setText(faceTxt + (cutoutBitmap == null
                ? " • ব্যাকগ্রাউন্ড নির্ভরযোগ্যভাবে আলাদা হয়নি; আসল ছবি রাখা হয়েছে।"
                : (replaceBgEnabled ? " • মুখ, চুল ও পোশাকের কিনারা প্রিভিউতে মিলিয়ে নিন। ভুল হলে আসল ব্যাকগ্রাউন্ড রাখুন।"
                : " • রং বেছে ব্যাকগ্রাউন্ডের প্রিভিউ দেখুন।")));
        tvAttire.setText(portraitInfo.attireLabelBn + " (ড্র্যাগ করে পজিশন ঠিক করুন)");
    }

    private void chooseBackground(int color) {
        if (loading || rawBitmap == null) return;
        if (cutoutBitmap == null) {
            Toast.makeText(this, "ব্যাকগ্রাউন্ড নির্ভরযোগ্যভাবে আলাদা হয়নি। একা, পরিষ্কার ব্যাকগ্রাউন্ডে তোলা ছবি নিন অথবা আসলটি রাখুন।", Toast.LENGTH_LONG).show();
            return;
        }
        suitMode = 0;
        bgColor = color;
        replaceBgEnabled = true;
        updateAiTexts();
        updateControlHighlights();
        reRenderPassport();
    }

    private void pickColor() {
        EditText input = new EditText(this);
        input.setSingleLine(true);
        input.setHint("#RRGGBB");
        input.setText(String.format(Locale.US, "#%06X", bgColor & 0x00ffffff));
        AlertDialog dialog = new AlertDialog.Builder(this).setTitle("নিজের ব্যাকগ্রাউন্ড রং")
                .setView(input).setNegativeButton("বাতিল", null).setPositiveButton("প্রয়োগ", null).create();
        dialog.setOnShowListener(d -> dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v -> {
            String hex = input.getText().toString().trim();
            if (!hex.matches("#?[0-9a-fA-F]{6}")) { input.setError("যেমন #2075D8"); return; }
            chooseBackground(Color.parseColor(hex.startsWith("#") ? hex : "#" + hex));
            dialog.dismiss();
        }));
        dialog.show();
    }

    private void setTileRotation(boolean rotate) {
        tileLandscapeOnSheet = rotate;
        updateControlHighlights();
        reRenderSheetOnly();
    }

    private void applyFourA4() {
        photoMmW = PassportSheetLayout.FOUR_PHOTO_W;
        photoMmH = PassportSheetLayout.FOUR_PHOTO_H;
        photoLandscape = false;
        sheetMmW = 297f;
        sheetMmH = 210f;
        sheetLandscape = true;
        tileLandscapeOnSheet = false;
        photosPerRow = 4;
        rowsCount = 1;
        spPhotoPreset.setSelection(4);
        spSheetPaper.setSelection(0);
        syncSizing();
    }

    private void syncSizing() {
        spPerRow.setSelection(photosPerRow - 2);
        spRows.setSelection(rowsCount == 0 ? 5 : rowsCount - 1);
        syncInputs();
        updateControlHighlights();
        reRenderPassport();
    }

    private void chooseSheetSpacing() {
        android.widget.LinearLayout content = new android.widget.LinearLayout(this);
        content.setOrientation(android.widget.LinearLayout.VERTICAL);
        int pad = Math.round(20 * getResources().getDisplayMetrics().density);
        content.setPadding(pad, 0, pad, 0);
        EditText margin = addSpacingField(content, "মার্জিন (mm)", sheetMargin);
        EditText gap = addSpacingField(content, "ছবির ফাঁক (mm)", sheetGap);
        android.widget.CheckBox marks = new android.widget.CheckBox(this);
        marks.setText("কাটার দাগ");
        marks.setChecked(sheetCutMarks);
        content.addView(marks);
        AlertDialog dialog = new AlertDialog.Builder(this).setTitle("প্রিন্ট লেআউট")
                .setView(content).setNegativeButton("বাতিল", null)
                .setPositiveButton("প্রয়োগ", null).create();
        dialog.setOnShowListener(ignored -> dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v -> {
            float m, g;
            try {
                m = Float.parseFloat(margin.getText().toString().trim().replace(',', '.'));
                g = Float.parseFloat(gap.getText().toString().trim().replace(',', '.'));
            } catch (NumberFormatException ex) {
                gap.setError("দুই ঘরেই মিলিমিটারে সংখ্যা দিন");
                return;
            }
            if (!PassportSheetLayout.validSpacing(m, g, marks.isChecked())) {
                gap.setError(marks.isChecked() ? "মার্জিন ১.৫–৩০, ফাঁক ৩–৩০ mm" : "মার্জিন ও ফাঁক ০–৩০ mm");
                return;
            }
            sheetMargin = m;
            sheetGap = g;
            sheetCutMarks = marks.isChecked();
            dialog.dismiss();
            reRenderSheetOnly();
        }));
        dialog.show();
    }

    private EditText addSpacingField(android.widget.LinearLayout content, String label, float value) {
        TextView hint = new TextView(this);
        hint.setText(label);
        content.addView(hint);
        EditText field = new EditText(this);
        field.setSingleLine(true);
        field.setInputType(android.text.InputType.TYPE_CLASS_NUMBER | android.text.InputType.TYPE_NUMBER_FLAG_DECIMAL);
        field.setText(Float.toString(value));
        content.addView(field);
        return field;
    }

    private void rememberSize() {
        lastSize.edit().putFloat("pw", photoMmW).putFloat("ph", photoMmH)
                .putFloat("sw", sheetMmW).putFloat("sh", sheetMmH)
                .putInt("cols", photosPerRow).putInt("rows", rowsCount)
                .putBoolean("rotate", tileLandscapeOnSheet)
                .putFloat("margin", sheetMargin).putFloat("gap", sheetGap)
                .putBoolean("cutMarks", sheetCutMarks).apply();
    }

    private void restoreLastSize() {
        if (!lastSize.contains("pw")) {
            Toast.makeText(this, "এখনো আগের মাপ নেই। ছবি/PDF সেভ বা প্রিন্ট করুন।", Toast.LENGTH_SHORT).show();
            return;
        }
        spPhotoPreset.setSelection(5);
        spSheetPaper.setSelection(4);
        photoMmW = lastSize.getFloat("pw", PassportSheetLayout.FOUR_PHOTO_W);
        photoMmH = lastSize.getFloat("ph", PassportSheetLayout.FOUR_PHOTO_H);
        sheetMmW = lastSize.getFloat("sw", 297f);
        sheetMmH = lastSize.getFloat("sh", 210f);
        photoLandscape = photoMmW > photoMmH;
        sheetLandscape = sheetMmW > sheetMmH;
        photosPerRow = lastSize.getInt("cols", 4);
        rowsCount = lastSize.getInt("rows", 1);
        tileLandscapeOnSheet = lastSize.getBoolean("rotate", false);
        float margin = lastSize.getFloat("margin", PassportSheetLayout.MARGIN);
        float gap = lastSize.getFloat("gap", PassportSheetLayout.GAP);
        boolean marks = lastSize.getBoolean("cutMarks", true);
        if (!PassportSheetLayout.validSpacing(margin, gap, marks)) {
            margin = PassportSheetLayout.MARGIN;
            gap = PassportSheetLayout.GAP;
            marks = true;
        }
        sheetMargin = margin;
        sheetGap = gap;
        sheetCutMarks = marks;
        syncSizing();
    }

    private PassportSheetLayout currentLayout() {
        return new PassportSheetLayout(sheetMmW, sheetMmH, photoMmW, photoMmH,
                photosPerRow, rowsCount, tileLandscapeOnSheet, sheetMargin, sheetGap, sheetCutMarks);
    }

    private void refreshActionAvailability() {
        findViewById(R.id.btn_pp_save_single).setEnabled(!loading && !singleExportBusy && croppedBitmap != null);
        boolean canPrint = !loading && croppedBitmap != null && renderedLayout != null;
        findViewById(R.id.btn_pp_save_pdf).setEnabled(canPrint);
        findViewById(R.id.btn_pp_print).setEnabled(canPrint);
    }

    private void reRenderPassport() {
        updateSheetSummary();
        if (loading || rawBitmap == null || portraitInfo == null) return;
        final int generation = ++renderGeneration;
        croppedBitmap = null;
        renderedLayout = null;
        refreshActionAvailability();
        final Bitmap src = rawBitmap, cut = cutoutBitmap;
        final NativeImageUtils.PortraitInfo info = portraitInfo;
        final float zoom = userZoom, px = panX, py = panY;
        final int sm = suitMode, bg = bgColor;
        final boolean rbg = replaceBgEnabled && cut != null;
        final boolean rotate = tileLandscapeOnSheet;
        final PassportSheetLayout layout = currentLayout();
        final int pxW = Math.round(photoMmW / 25.4f * 300f);
        final int pxH = Math.round(photoMmH / 25.4f * 300f);
        executor.execute(() -> {
            if (generation != renderGeneration) return;
            try {
                Bitmap single = NativeImageUtils.renderPassportPhoto(src, cut, info, pxW, pxH, zoom, px, py, sm, bg, rbg);
                Bitmap preview = layout.rows > 0 ? PassportSheetRenderer.preview(single, layout, rotate) : null;
                runOnUiThread(() -> {
                    if (isDestroyed() || generation != renderGeneration) return;
                    croppedBitmap = single;
                    renderedLayout = preview == null ? null : layout;
                    ivSingle.setImageBitmap(single);
                    ivA4Preview.setImageBitmap(preview);
                    refreshActionAvailability();
                });
            } catch (RuntimeException e) {
                runOnUiThread(() -> {
                    if (generation != renderGeneration || isDestroyed()) return;
                    ivA4Preview.setImageDrawable(null);
                    tvAiStatus.setText("প্রিভিউ তৈরি হয়নি। মাপ বা ছবি বদলে আবার চেষ্টা করুন।");
                });
            }
        });
    }

    private void reRenderSheetOnly() { reRenderPassport(); }

    private void saveSinglePhoto() {
        if (croppedBitmap == null || loading || singleExportBusy) return;
        android.widget.LinearLayout box = new android.widget.LinearLayout(this);
        box.setOrientation(android.widget.LinearLayout.VERTICAL);
        int pad = Math.round(20 * getResources().getDisplayMetrics().density);
        box.setPadding(pad, pad / 2, pad, 0);
        Spinner formats = new Spinner(this);
        formats.setContentDescription("ছবির ফরম্যাট");
        ArrayAdapter<String> adapter = new ArrayAdapter<>(this, android.R.layout.simple_spinner_item,
                new String[]{"PNG", "JPEG"});
        adapter.setDropDownViewResource(android.R.layout.simple_spinner_dropdown_item);
        formats.setAdapter(adapter);
        box.addView(formats);
        EditText dpi = outputField(box, "DPI (72–600)", "300");
        EditText kib = outputField(box, "সর্বোচ্চ KiB (ঐচ্ছিক, ১–৮১৯২)", "");
        TextView hint = new TextView(this);
        hint.setText("DPI থেকে পিক্সেল মাপ হিসাব হবে, নতুন ডিটেইল যোগ হবে না। "
                + "ফাইলের সীমা মেলাতে পিক্সেল কমানো হবে না। A4 প্রিন্ট বদলাবে না।");
        box.addView(hint);
        AlertDialog dialog = new AlertDialog.Builder(this).setTitle("একক ছবি সেভ")
                .setView(box).setNegativeButton("বাতিল", null).setPositiveButton("পরীক্ষা করুন", null).create();
        dialog.setOnShowListener(event -> dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v -> {
            int density, max;
            try {
                density = Integer.parseInt(dpi.getText().toString().trim());
                PassportImageFile.dimensions(photoMmW, photoMmH, density);
            } catch (IllegalArgumentException ex) {
                dpi.setError("৭২–৬০০ DPI দিন। বড় মাপে DPI কমান (৪০৯৬ px / ৪ MP সীমা)।");
                return;
            }
            try {
                String entered = kib.getText().toString().trim();
                max = entered.isEmpty() ? 0 : Integer.parseInt(entered);
                if (!entered.isEmpty() && max < 1) throw new IllegalArgumentException();
                PassportImageFile.byteLimit(max);
            } catch (IllegalArgumentException ex) {
                kib.setError("১–৮১৯২ KiB দিন অথবা খালি রাখুন।");
                return;
            }
            dialog.dismiss();
            prepareSingleImage(PassportImageFile.Format.values()[formats.getSelectedItemPosition()], density, max);
        }));
        dialog.show();
    }

    private EditText outputField(android.widget.LinearLayout box, String label, String value) {
        TextView caption = new TextView(this);
        caption.setText(label);
        box.addView(caption);
        EditText field = new EditText(this);
        field.setSingleLine(true);
        field.setInputType(android.text.InputType.TYPE_CLASS_NUMBER);
        field.setContentDescription(label);
        field.setText(value);
        box.addView(field);
        return field;
    }

    private void prepareSingleImage(PassportImageFile.Format format, int dpi, int kib) {
        if (croppedBitmap == null || rawBitmap == null || loading || singleExportBusy) return;
        int generation = renderGeneration;
        int[] size = PassportImageFile.dimensions(photoMmW, photoMmH, dpi);
        Bitmap source = rawBitmap, mask = cutoutBitmap;
        NativeImageUtils.PortraitInfo profile = new NativeImageUtils.PortraitInfo();
        profile.centerX = portraitInfo.centerX;
        profile.crownY = portraitInfo.crownY;
        profile.chinY = portraitInfo.chinY;
        float zoom = userZoom, x = panX * size[0] / croppedBitmap.getWidth(),
                y = panY * size[1] / croppedBitmap.getHeight();
        int suit = suitMode, color = bgColor;
        boolean replace = replaceBgEnabled && mask != null;
        Runtime rt = Runtime.getRuntime();
        long free = rt.maxMemory() - (rt.totalMemory() - rt.freeMemory());
        long needed = (long) size[0] * size[1] * 4 + 4L * PassportImageFile.byteLimit(kib) + 5L * 1024 * 1024;
        if (free < needed) {
            Toast.makeText(this, "পর্যাপ্ত মেমরি নেই। DPI বা ছবির মাপ কমান।", Toast.LENGTH_LONG).show();
            return;
        }
        singleExportBusy = true;
        refreshActionAvailability();
        Toast.makeText(this, "ছবির মাপ ও ফাইলের আকার পরীক্ষা হচ্ছে…", Toast.LENGTH_SHORT).show();
        executor.execute(() -> {
            Bitmap rendered = null;
            try {
                rendered = NativeImageUtils.renderPassportPhoto(source, mask, profile, size[0], size[1],
                        zoom, x, y, suit, color, replace);
                Bitmap output = rendered;
                boolean png = format == PassportImageFile.Format.PNG;
                if (!png) new android.graphics.Canvas(output).drawColor(Color.WHITE,
                        android.graphics.PorterDuff.Mode.DST_OVER);
                PassportImageFile.Result result = PassportImageFile.encode(format, size[0], size[1], dpi, kib,
                        (quality, stream) -> output.compress(png ? Bitmap.CompressFormat.PNG
                                : Bitmap.CompressFormat.JPEG, quality, stream));
                runOnUiThread(() -> {
                    if (isFinishing() || isDestroyed()) return;
                    if (generation != renderGeneration) {
                        finishSingleExport();
                        Toast.makeText(this, "ছবি বদলেছে। আবার সেভ করুন।", Toast.LENGTH_SHORT).show();
                    } else showSingleResult(result);
                });
            } catch (Exception | OutOfMemoryError ex) {
                runOnUiThread(() -> {
                    if (isFinishing() || isDestroyed()) return;
                    finishSingleExport();
                    String message = ex instanceof PassportImageFile.LimitExceeded
                            ? "এই মাপে KiB সীমা মেলেনি। কিছু সেভ হয়নি। JPEG বা কম DPI চেষ্টা করুন।"
                            : "ছবি তৈরি হয়নি। কম DPI বা ছোট মাপ চেষ্টা করুন।";
                    Toast.makeText(this, message, Toast.LENGTH_LONG).show();
                });
            } finally {
                if (rendered != null && rendered != source && rendered != mask) rendered.recycle();
            }
        });
    }

    private void showSingleResult(PassportImageFile.Result result) {
        String detail = String.format(Locale.US, "%s · %d × %d px · %d DPI%n%,d bytes (%.2f KiB)",
                result.format.label, result.width, result.height, result.dpi,
                result.bytes.length, result.bytes.length / 1024.0);
        new AlertDialog.Builder(this).setTitle("ফাইল প্রস্তুত").setMessage(detail)
                .setNegativeButton("বাতিল", (d, v) -> finishSingleExport())
                .setOnCancelListener(d -> finishSingleExport())
                .setPositiveButton("ফাইল সেভ করুন", (d, v) -> {
                    pendingSingle = result;
                    String name = "camlab_Passport_" + System.currentTimeMillis() + "." + result.format.extension;
                    try {
                        if (result.format == PassportImageFile.Format.PNG) savePassportPng.launch(name);
                        else savePassportJpeg.launch(name);
                    } catch (RuntimeException ex) {
                        finishSingleExport();
                        Toast.makeText(this, "ফাইল সেভ করার জায়গা খোলা যায়নি।", Toast.LENGTH_SHORT).show();
                    }
                }).show();
    }

    private void writeSingleDestination(Uri destination) {
        PassportImageFile.Result result = pendingSingle;
        pendingSingle = null;
        if (destination == null || result == null) {
            finishSingleExport();
            if (destination != null) Toast.makeText(this, "সেশন বদলেছে। আবার ছবি সেভ করুন।", Toast.LENGTH_SHORT).show();
            return;
        }
        executor.execute(() -> {
            boolean finished = false;
            try (java.io.OutputStream stream = getContentResolver().openOutputStream(destination, "wt")) {
                if (stream == null) throw new java.io.IOException("No destination stream");
                stream.write(result.bytes);
                stream.flush();
                finished = true;
            } catch (Exception ex) { finished = false; }
            boolean saved = finished;
            runOnUiThread(() -> {
                if (isFinishing() || isDestroyed()) return;
                finishSingleExport();
                Toast.makeText(this, saved ? result.format.label + " সেভ হয়েছে: " + result.bytes.length + " bytes"
                        : "ছবি সেভ হয়নি।", Toast.LENGTH_LONG).show();
            });
        });
    }

    private void finishSingleExport() {
        pendingSingle = null;
        singleExportBusy = false;
        refreshActionAvailability();
    }

    private void saveA4Pdf() {
        Bitmap photo = croppedBitmap;
        PassportSheetLayout layout = renderedLayout;
        boolean rotate = tileLandscapeOnSheet;
        if (photo == null || layout == null) return;
        rememberSize();
        executor.execute(() -> {
            try {
                String name = "camlab_Passport_Sheet_" + System.currentTimeMillis() + ".pdf";
                File saved = NativePdfUtils.savePassportPdf(this, photo, layout, rotate, name);
                runOnUiThread(() -> {
                    if (!isDestroyed()) NativePdfUtils.shareFile(this, saved, "application/pdf");
                });
            } catch (Exception e) {
                runOnUiThread(() -> Toast.makeText(this, "PDF তৈরি করা যায়নি।", Toast.LENGTH_SHORT).show());
            }
        });
    }

    private void printA4Sheet() {
        if (croppedBitmap == null || renderedLayout == null) return;
        try {
            NativePdfUtils.printPassport(this, croppedBitmap, renderedLayout, tileLandscapeOnSheet);
            rememberSize();
        } catch (RuntimeException e) {
            Toast.makeText(this, "প্রিন্ট খুলতে পারিনি। পেজ PDF সেভ করে 100% স্কেলে প্রিন্ট করুন।", Toast.LENGTH_LONG).show();
        }
    }

    @Override
    protected void onDestroy() {
        pendingSingle = null;
        super.onDestroy();
        renderGeneration++;
        executor.shutdownNow();
    }
}
