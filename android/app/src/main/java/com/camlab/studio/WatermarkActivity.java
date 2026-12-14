package com.camlab.studio;

import android.Manifest;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Typeface;
import android.net.Uri;
import android.os.Bundle;
import android.widget.Button;
import android.widget.EditText;
import android.widget.SeekBar;
import android.widget.TextView;
import android.widget.Toast;

import androidx.activity.result.ActivityResultLauncher;
import androidx.activity.result.contract.ActivityResultContracts;
import androidx.appcompat.app.AlertDialog;
import androidx.appcompat.app.AppCompatActivity;
import androidx.core.content.ContextCompat;

import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/**
 * Watermark, Signature & Document Annotation Studio Activity.
 * Supports: Freehand Pen, Yellow Highlighter, Mosaic/Pixelate Redaction Brush,
 * Custom Draggable Text Overlay, Text Watermark, Official Stamps, Smart Eraser,
 * Signature Pad, and Export (JPG, PDF, Print).
 */
public class WatermarkActivity extends AppCompatActivity {

    public static final String EXTRA_IMAGE_URI = "image_uri";

    private Bitmap rawBitmap;
    private Bitmap processedBitmap;

    private DocumentDoodleView doodleView;
    private EditText etWatermarkText;
    private SeekBar sbOpacity, sbFontSize;
    private TextView tvOpacityVal, tvFontVal, tvStatus;
    private Button btnPlaceDiag, btnPlaceCenter, btnPlaceCorner;
    private Button btnColorWhite, btnColorBlack, btnColorRed, btnColorBlue;
    private Button btnDoodleView, btnDoodlePen, btnDoodleHighlight, btnDoodleMosaic;
    private Button btnDoodleBlack, btnDoodleRed, btnDoodleBlue;

    private int placement = 0; // 0=Diagonal, 1=Center, 2=CornerBottomRight
    private int wmColor = Color.WHITE;
    private int opacity = 55;   // 0–100
    private int fontSize = 36; // sp-equivalent

    private final ExecutorService executor = Executors.newSingleThreadExecutor();

    private ActivityResultLauncher<Intent> cameraLauncher;
    private ActivityResultLauncher<String> galleryLauncher;
    private ActivityResultLauncher<String> cameraPermLauncher;
    private ActivityResultLauncher<String> signaturePngLauncher;
    private Bitmap pendingSignaturePng;
    private boolean signatureExportBusy;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_watermark);

        doodleView = findViewById(R.id.doodle_view);
        etWatermarkText = findViewById(R.id.et_wm_text);
        sbOpacity = findViewById(R.id.sb_wm_opacity);
        sbFontSize = findViewById(R.id.sb_wm_font);
        tvOpacityVal = findViewById(R.id.tv_wm_opacity_val);
        tvFontVal = findViewById(R.id.tv_wm_font_val);
        tvStatus = findViewById(R.id.tv_wm_status);
        btnPlaceDiag = findViewById(R.id.btn_wm_diag);
        btnPlaceCenter = findViewById(R.id.btn_wm_center);
        btnPlaceCorner = findViewById(R.id.btn_wm_corner);
        btnColorWhite = findViewById(R.id.btn_wm_color_white);
        btnColorBlack = findViewById(R.id.btn_wm_color_black);
        btnColorRed = findViewById(R.id.btn_wm_color_red);
        btnColorBlue = findViewById(R.id.btn_wm_color_blue);

        btnDoodleView = findViewById(R.id.btn_doodle_view);
        btnDoodlePen = findViewById(R.id.btn_doodle_pen);
        btnDoodleHighlight = findViewById(R.id.btn_doodle_highlight);
        btnDoodleMosaic = findViewById(R.id.btn_doodle_mosaic);
        btnDoodleBlack = findViewById(R.id.btn_doodle_black);
        btnDoodleRed = findViewById(R.id.btn_doodle_red);
        btnDoodleBlue = findViewById(R.id.btn_doodle_blue);

        cameraLauncher = registerForActivityResult(new ActivityResultContracts.StartActivityForResult(), res -> {
            if (res.getResultCode() == RESULT_OK && res.getData() != null && res.getData().getData() != null) {
                loadUri(res.getData().getData());
            }
        });
        galleryLauncher = registerForActivityResult(new ActivityResultContracts.GetContent(), uri -> {
            if (uri != null) loadUri(uri);
        });
        cameraPermLauncher = registerForActivityResult(new ActivityResultContracts.RequestPermission(), granted -> {
            if (granted) launchCamera();
            else Toast.makeText(this, "ক্যামেরা পারমিশন প্রয়োজন!", Toast.LENGTH_SHORT).show();
        });

        findViewById(R.id.btn_wm_back).setOnClickListener(v -> finish());
        findViewById(R.id.btn_wm_camera).setOnClickListener(v -> checkCameraAndLaunch());
        findViewById(R.id.btn_wm_gallery).setOnClickListener(v -> galleryLauncher.launch("image/*"));

        // Doodle, Highlighter, Mosaic Redact & Text Overlay Controls
        btnDoodleView.setOnClickListener(v -> setDoodleMode(DocumentDoodleView.MODE_NONE));
        btnDoodlePen.setOnClickListener(v -> setDoodleMode(DocumentDoodleView.MODE_PEN));
        btnDoodleHighlight.setOnClickListener(v -> setDoodleMode(DocumentDoodleView.MODE_HIGHLIGHTER));
        btnDoodleMosaic.setOnClickListener(v -> setDoodleMode(DocumentDoodleView.MODE_MOSAIC));

        btnDoodleBlack.setOnClickListener(v -> setDoodleColor(Color.parseColor("#0F172A")));
        btnDoodleRed.setOnClickListener(v -> setDoodleColor(Color.parseColor("#DC2626")));
        btnDoodleBlue.setOnClickListener(v -> setDoodleColor(Color.parseColor("#1D4ED8")));

        findViewById(R.id.btn_doodle_text).setOnClickListener(v -> promptAddTextBox());
        findViewById(R.id.btn_doodle_undo).setOnClickListener(v -> {
            if (doodleView.undo()) {
                tvStatus.setText("↩️ শেষ অঙ্কন বাতিল করা হয়েছে");
            }
        });
        findViewById(R.id.btn_doodle_clear).setOnClickListener(v -> {
            doodleView.clearDoodles();
            tvStatus.setText("🧹 ডুডল ও টেক্সট পরিষ্কার করা হয়েছে");
        });

        sbOpacity.setMax(100);
        sbOpacity.setProgress(opacity);
        sbOpacity.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onProgressChanged(SeekBar sb, int progress, boolean fromUser) {
                opacity = progress; tvOpacityVal.setText(progress + "%"); applyWatermark();
            }
            @Override public void onStartTrackingTouch(SeekBar sb) {}
            @Override public void onStopTrackingTouch(SeekBar sb) {}
        });

        sbFontSize.setMax(80);
        sbFontSize.setProgress(fontSize - 16);
        sbFontSize.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onProgressChanged(SeekBar sb, int progress, boolean fromUser) {
                fontSize = progress + 16; tvFontVal.setText(fontSize + "sp"); applyWatermark();
            }
            @Override public void onStartTrackingTouch(SeekBar sb) {}
            @Override public void onStopTrackingTouch(SeekBar sb) {}
        });

        tvOpacityVal.setText(opacity + "%");
        tvFontVal.setText(fontSize + "sp");

        btnPlaceDiag.setOnClickListener(v -> { placement = 0; updatePlacementHighlights(); applyWatermark(); });
        btnPlaceCenter.setOnClickListener(v -> { placement = 1; updatePlacementHighlights(); applyWatermark(); });
        btnPlaceCorner.setOnClickListener(v -> { placement = 2; updatePlacementHighlights(); applyWatermark(); });

        btnColorWhite.setOnClickListener(v -> { wmColor = Color.WHITE; updateColorHighlights(); applyWatermark(); });
        btnColorBlack.setOnClickListener(v -> { wmColor = Color.BLACK; updateColorHighlights(); applyWatermark(); });
        btnColorRed.setOnClickListener(v -> { wmColor = Color.parseColor("#DC2626"); updateColorHighlights(); applyWatermark(); });
        btnColorBlue.setOnClickListener(v -> { wmColor = Color.parseColor("#1D4ED8"); updateColorHighlights(); applyWatermark(); });

        etWatermarkText.setOnEditorActionListener((v, actionId, event) -> { applyWatermark(); return false; });
        etWatermarkText.setOnFocusChangeListener((v, hasFocus) -> { if (!hasFocus) applyWatermark(); });

        findViewById(R.id.btn_wm_stamp_approved).setOnClickListener(v -> applyStampToDocument("APPROVED"));
        findViewById(R.id.btn_wm_stamp_verified).setOnClickListener(v -> applyStampToDocument("VERIFIED"));
        findViewById(R.id.btn_wm_stamp_paid).setOnClickListener(v -> applyStampToDocument("PAID"));
        findViewById(R.id.btn_wm_stamp_conf).setOnClickListener(v -> applyStampToDocument("CONFIDENTIAL"));
        findViewById(R.id.btn_wm_eraser).setOnClickListener(v -> applySmartEraser());

        SignaturePadView sigPad = findViewById(R.id.sig_pad_view);
        findViewById(R.id.btn_sig_clear).setOnClickListener(v -> sigPad.clear());
        findViewById(R.id.btn_sig_undo).setOnClickListener(v -> sigPad.undo());
        findViewById(R.id.btn_sig_redo).setOnClickListener(v -> sigPad.redo());
        Runnable updateInkActions = () -> {
            findViewById(R.id.btn_sig_undo).setEnabled(sigPad.hasSignature());
            findViewById(R.id.btn_sig_redo).setEnabled(sigPad.canRedo());
            findViewById(R.id.btn_sig_png).setEnabled(sigPad.hasSignature() && !signatureExportBusy);
        };
        sigPad.setOnInkChanged(updateInkActions);
        updateInkActions.run();
        signaturePngLauncher = registerForActivityResult(new ActivityResultContracts.CreateDocument("image/png"), uri -> {
            Bitmap snapshot = pendingSignaturePng;
            pendingSignaturePng = null;
            if (uri == null || snapshot == null) {
                if (snapshot != null) snapshot.recycle();
                signatureExportBusy = false;
                updateInkActions.run();
                if (uri != null) tvStatus.setText("সেশন বদলেছে। আবার PNG সেভ করুন।");
                return;
            }
            executor.execute(() -> {
                boolean success;
                try (java.io.OutputStream stream = getContentResolver().openOutputStream(uri, "wt")) {
                    if (stream == null || !snapshot.compress(Bitmap.CompressFormat.PNG, 100, stream))
                        throw new java.io.IOException("Could not encode PNG");
                    success = true;
                } catch (Exception ex) {
                    success = false;
                } finally {
                    snapshot.recycle();
                }
                final boolean saved = success;
                runOnUiThread(() -> {
                    if (isFinishing() || isDestroyed()) return;
                    signatureExportBusy = false;
                    updateInkActions.run();
                    tvStatus.setText(saved ? "স্বচ্ছ স্বাক্ষর PNG সেভ হয়েছে" : "স্বাক্ষর PNG সেভ হয়নি");
                });
            });
        });
        findViewById(R.id.btn_sig_png).setOnClickListener(v -> {
            if (signatureExportBusy) return;
            try {
                pendingSignaturePng = sigPad.exportSignatureBitmap();
                if (pendingSignaturePng == null) {
                    tvStatus.setText("স্বাক্ষর থেকে PNG তৈরি করা যায়নি।");
                    return;
                }
                signatureExportBusy = true;
                updateInkActions.run();
                signaturePngLauncher.launch("camlab_signature.png");
            } catch (RuntimeException | OutOfMemoryError ex) {
                if (pendingSignaturePng != null) pendingSignaturePng.recycle();
                pendingSignaturePng = null;
                signatureExportBusy = false;
                updateInkActions.run();
                tvStatus.setText("স্বাক্ষর PNG তৈরি করা যায়নি।");
            }
        });
        findViewById(R.id.btn_sig_stamp).setOnClickListener(v -> stampSignatureOnDocument(sigPad));

        findViewById(R.id.btn_wm_apply).setOnClickListener(v -> applyWatermark());
        findViewById(R.id.btn_wm_save_jpg).setOnClickListener(v -> saveImage());
        findViewById(R.id.btn_wm_save_pdf).setOnClickListener(v -> savePdf());
        findViewById(R.id.btn_wm_print).setOnClickListener(v -> print());

        updatePlacementHighlights();
        updateColorHighlights();
        updateDoodleModeHighlights();
        updateDoodleColorHighlights();

        String passedUri = getIntent().getStringExtra(EXTRA_IMAGE_URI);
        if (passedUri != null && !passedUri.isEmpty()) {
            loadUri(Uri.parse(passedUri));
        }
    }

    private void setDoodleMode(int mode) {
        doodleView.setDrawMode(mode);
        updateDoodleModeHighlights();
        if (mode == DocumentDoodleView.MODE_PEN) {
            tvStatus.setText("🖊️ কলম মোড: ডকুমেন্টের ওপর আঙুল দিয়ে আঁকুন");
        } else if (mode == DocumentDoodleView.MODE_HIGHLIGHTER) {
            tvStatus.setText("🖍️ হাইলাইটার মোড: গুরুত্বপূর্ণ অংশ হলুদ দাগ দিন");
        } else if (mode == DocumentDoodleView.MODE_MOSAIC) {
            tvStatus.setText("🔲 মোজাইক ব্লার: গোপন তথ্য (NID/ফোন) ঢাকতে ঘষুন");
        } else {
            tvStatus.setText("👆 স্ক্রল মোড (টেক্সট বক্স টেনে সরাতে পারবেন)");
        }
    }

    private void setDoodleColor(int color) {
        doodleView.setPenColor(color);
        updateDoodleColorHighlights();
        if (doodleView.getDrawMode() == DocumentDoodleView.MODE_NONE) {
            setDoodleMode(DocumentDoodleView.MODE_PEN);
        }
    }

    private void updateDoodleModeHighlights() {
        int m = doodleView.getDrawMode();
        setChipActive(btnDoodleView, m == DocumentDoodleView.MODE_NONE);
        setChipActive(btnDoodlePen, m == DocumentDoodleView.MODE_PEN);
        setChipActive(btnDoodleHighlight, m == DocumentDoodleView.MODE_HIGHLIGHTER);
        setChipActive(btnDoodleMosaic, m == DocumentDoodleView.MODE_MOSAIC);
    }

    private void updateDoodleColorHighlights() {
        int c = doodleView.getPenColor();
        setChipActive(btnDoodleBlack, c == Color.parseColor("#0F172A"));
        setChipActive(btnDoodleRed, c == Color.parseColor("#DC2626"));
        setChipActive(btnDoodleBlue, c == Color.parseColor("#1D4ED8"));
    }

    private void promptAddTextBox() {
        if (rawBitmap == null) {
            Toast.makeText(this, "আগে একটি ডকুমেন্ট ছবি ইমপোর্ট করুন!", Toast.LENGTH_SHORT).show();
            return;
        }
        EditText input = new EditText(this);
        input.setHint("ডকুমেন্টের ওপর লেখার টেক্সট লিখুন...");
        new AlertDialog.Builder(this)
                .setTitle("🔤 টেক্সট বক্স যোগ করুন")
                .setView(input)
                .setPositiveButton("যোগ করুন", (d, w) -> {
                    String txt = input.getText().toString().trim();
                    if (!txt.isEmpty()) {
                        doodleView.addTextBox(txt, doodleView.getPenColor());
                        setDoodleMode(DocumentDoodleView.MODE_NONE);
                        tvStatus.setText("🔤 টেক্সট বক্স যোগ হয়েছে — টেনে অবস্থান ঠিক করুন!");
                    }
                })
                .setNegativeButton("বাতিল", null)
                .show();
    }

    private void applyStampToDocument(String label) {
        if (rawBitmap == null) {
            Toast.makeText(this, "আগে একটি ডকুমেন্ট ছবি ইমপোর্ট করুন!", Toast.LENGTH_SHORT).show();
            return;
        }
        executor.execute(() -> {
            Bitmap stamped = NativeImageUtils.drawOfficialStamp(rawBitmap, label);
            runOnUiThread(() -> {
                rawBitmap = stamped;
                processedBitmap = stamped;
                doodleView.setBaseBitmap(processedBitmap);
                tvStatus.setText("💮 অফিশিয়াল সিল (" + label + ") যোগ করা হয়েছে!");
            });
        });
    }

    private void stampSignatureOnDocument(SignaturePadView sigPad) {
        if (rawBitmap == null) {
            Toast.makeText(this, "আগে একটি ডকুমেন্ট ছবি ইমপোর্ট করুন!", Toast.LENGTH_SHORT).show();
            return;
        }
        final Bitmap sigBmp;
        try {
            sigBmp = sigPad.exportSignatureBitmap();
        } catch (RuntimeException | OutOfMemoryError ex) {
            tvStatus.setText("স্বাক্ষরের ছবি তৈরি হয়নি");
            return;
        }
        if (sigBmp == null) {
            Toast.makeText(this, "প্রথমে সিগনেচার প্যাডে স্বাক্ষর আঁকুন!", Toast.LENGTH_SHORT).show();
            return;
        }
        executor.execute(() -> {
            Bitmap out = rawBitmap.copy(Bitmap.Config.ARGB_8888, true);
            Canvas c = new Canvas(out);
            float scale = Math.min(out.getWidth() * .30f / sigBmp.getWidth(),
                    out.getHeight() * .20f / sigBmp.getHeight());
            float sigW = sigBmp.getWidth() * scale;
            float sigH = sigBmp.getHeight() * scale;
            float dx = out.getWidth() - sigW - out.getWidth() * 0.05f;
            float dy = out.getHeight() - sigH - out.getHeight() * 0.05f;
            c.drawBitmap(sigBmp, null, new android.graphics.RectF(dx, dy, dx + sigW, dy + sigH),
                    new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG));
            sigBmp.recycle();
            runOnUiThread(() -> {
                rawBitmap = out;
                processedBitmap = out;
                doodleView.setBaseBitmap(processedBitmap);
                tvStatus.setText("✒️ ডিজিটাল সিগনেচার ডকুমেন্টে বসানো হয়েছে!");
            });
        });
    }

    private void applySmartEraser() {
        if (rawBitmap == null) {
            Toast.makeText(this, "আগে একটি ডকুমেন্ট ছবি ইমপোর্ট করুন!", Toast.LENGTH_SHORT).show();
            return;
        }
        executor.execute(() -> {
            Bitmap cleaned = NativeImageUtils.smartEraseClean(rawBitmap);
            runOnUiThread(() -> {
                rawBitmap = cleaned;
                processedBitmap = cleaned;
                doodleView.setBaseBitmap(processedBitmap);
                tvStatus.setText("🧹 স্মার্ট ইরেজার: দাগ ও ছায়া পরিষ্কার হয়েছে!");
            });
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
        intent.putExtra(InAppCameraActivity.EXTRA_SCAN_MODE, "watermark");
        cameraLauncher.launch(intent);
    }

    private void loadUri(Uri uri) {
        tvStatus.setText("ছবি লোড হচ্ছে...");
        executor.execute(() -> {
            Bitmap bmp = NativeImageUtils.loadBitmapSafe(this, uri, 2000);
            runOnUiThread(() -> {
                if (bmp == null) {
                    Toast.makeText(this, "ছবি খোলা যায়নি", Toast.LENGTH_SHORT).show();
                    return;
                }
                rawBitmap = bmp;
                processedBitmap = bmp;
                doodleView.clearDoodles();
                doodleView.setBaseBitmap(bmp);
                tvStatus.setText("✅ ছবি লোড হয়েছে — কলম/মোজাইক আঁকুন বা ওয়াটারমার্ক দিন");
            });
        });
    }

    private void applyWatermark() {
        if (rawBitmap == null) return;
        String text = etWatermarkText.getText().toString().trim();
        if (text.isEmpty()) text = "camlab";

        final String wmText = text;
        final int wmOpacity = opacity;
        final int wmFontSize = fontSize;
        final int wmPlacement = placement;
        final int color = wmColor;
        final Bitmap src = rawBitmap;

        executor.execute(() -> {
            Bitmap result = src.copy(Bitmap.Config.ARGB_8888, true);
            Canvas canvas = new Canvas(result);
            int w = result.getWidth(), h = result.getHeight();
            float densityScale = Math.min(w, h) / 500f;

            Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
            paint.setColor(color);
            paint.setAlpha(Math.round(wmOpacity / 100f * 255));
            paint.setTextSize(wmFontSize * densityScale);
            paint.setTypeface(Typeface.create(Typeface.DEFAULT_BOLD, Typeface.BOLD));

            float textW = paint.measureText(wmText);

            if (wmPlacement == 0) {
                canvas.save();
                canvas.rotate(-35f, w / 2f, h / 2f);
                float stepX = textW * 1.5f;
                float stepY = wmFontSize * densityScale * 3f;
                for (float fy = -h; fy < h * 2f; fy += stepY) {
                    for (float fx = -w; fx < w * 2f; fx += stepX) {
                        canvas.drawText(wmText, fx, fy, paint);
                    }
                }
                canvas.restore();
            } else if (wmPlacement == 1) {
                float x = (w - textW) / 2f;
                float y = h / 2f;
                canvas.drawText(wmText, x, y, paint);
            } else {
                float margin = 24f * densityScale;
                float x = w - textW - margin;
                float y = h - margin;
                canvas.drawText(wmText, x, y, paint);
            }

            runOnUiThread(() -> {
                processedBitmap = result;
                doodleView.setBaseBitmap(processedBitmap);
                tvStatus.setText("ওয়াটারমার্ক প্রযুক্ত হয়েছে");
            });
        });
    }

    private Bitmap buildFinalBitmap() {
        Bitmap annotated = doodleView.exportAnnotatedBitmap();
        if (annotated != null) return annotated;
        return processedBitmap != null ? processedBitmap : rawBitmap;
    }

    private void setChipActive(Button btn, boolean active) {
        if (btn == null) return;
        btn.setBackgroundResource(active ? R.drawable.bg_chip : R.drawable.bg_btn_outline);
        btn.setTextColor(active ? Color.parseColor("#00896C") : Color.parseColor("#0F172A"));
    }

    private void updatePlacementHighlights() {
        setChipActive(btnPlaceDiag, placement == 0);
        setChipActive(btnPlaceCenter, placement == 1);
        setChipActive(btnPlaceCorner, placement == 2);
    }

    private void updateColorHighlights() {
        setChipActive(btnColorWhite, wmColor == Color.WHITE);
        setChipActive(btnColorBlack, wmColor == Color.BLACK);
        setChipActive(btnColorRed, wmColor == Color.parseColor("#DC2626"));
        setChipActive(btnColorBlue, wmColor == Color.parseColor("#1D4ED8"));
    }

    private void saveImage() {
        Bitmap finalBmp = buildFinalBitmap();
        if (finalBmp == null) {
            Toast.makeText(this, "আগে একটি ছবি লোড করুন!", Toast.LENGTH_SHORT).show();
            return;
        }
        tvStatus.setText("সংরক্ষণ হচ্ছে...");
        executor.execute(() -> {
            try {
                String name = DocumentStore.getDocNamePrefix(this) + "Edited_" + System.currentTimeMillis() + ".jpg";
                NativePdfUtils.saveBitmapImage(this, finalBmp, name, Bitmap.CompressFormat.JPEG);
                runOnUiThread(() -> {
                    tvStatus.setText("✅ JPG সংরক্ষিত!");
                    Toast.makeText(this, "✅ সংরক্ষিত: Downloads/camlab/" + name, Toast.LENGTH_LONG).show();
                });
            } catch (Exception e) {
                runOnUiThread(() -> Toast.makeText(this, "সংরক্ষণ ব্যর্থ", Toast.LENGTH_SHORT).show());
            }
        });
    }

    private void savePdf() {
        Bitmap finalBmp = buildFinalBitmap();
        if (finalBmp == null) {
            Toast.makeText(this, "আগে একটি ছবি লোড করুন!", Toast.LENGTH_SHORT).show();
            return;
        }
        tvStatus.setText("PDF তৈরি হচ্ছে...");
        executor.execute(() -> {
            try {
                List<Bitmap> pages = new ArrayList<>();
                pages.add(finalBmp);
                String name = DocumentStore.getDocNamePrefix(this) + "Edited_" + System.currentTimeMillis() + ".pdf";
                NativePdfUtils.saveBitmapsToPdf(this, pages, name, true);
                runOnUiThread(() -> {
                    tvStatus.setText("✅ PDF সংরক্ষিত!");
                    Toast.makeText(this, "✅ PDF সংরক্ষিত: Downloads/camlab/" + name, Toast.LENGTH_LONG).show();
                });
            } catch (Exception e) {
                runOnUiThread(() -> Toast.makeText(this, "PDF তৈরি ব্যর্থ", Toast.LENGTH_SHORT).show());
            }
        });
    }

    private void print() {
        Bitmap finalBmp = buildFinalBitmap();
        if (finalBmp == null) {
            Toast.makeText(this, "আগে একটি ছবি লোড করুন!", Toast.LENGTH_SHORT).show();
            return;
        }
        NativePdfUtils.printBitmap(this, finalBmp, "camlab Studio Print", true);
    }

    @Override
    protected void onDestroy() {
        if (pendingSignaturePng != null) pendingSignaturePng.recycle();
        pendingSignaturePng = null;
        super.onDestroy();
        executor.shutdown();
    }
}
