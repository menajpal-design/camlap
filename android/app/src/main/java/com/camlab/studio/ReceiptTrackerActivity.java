package com.camlab.studio;

import android.Manifest;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.graphics.Bitmap;
import android.graphics.Color;
import android.graphics.Typeface;
import android.net.Uri;
import android.os.Bundle;
import android.text.InputType;
import android.view.Gravity;
import android.view.View;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.widget.TextView;
import android.widget.Toast;

import androidx.activity.result.ActivityResultLauncher;
import androidx.activity.result.contract.ActivityResultContracts;
import androidx.appcompat.app.AlertDialog;
import androidx.appcompat.app.AppCompatActivity;
import androidx.core.content.ContextCompat;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.File;
import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Date;
import java.util.List;
import java.util.Locale;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/**
 * Module 5: Receipt & Invoice Expense Tracker Activity.
 * Scans/imports a receipt photo, extracts text via offline OCR, parses Merchant, Date & Total Amount
 * via regex, persists entries in camlab_prefs JSON ledger, displays running Total Expense,
 * and exports an Excel-compatible .csv spreadsheet via NativePdfUtils.exportToExcelCsv.
 */
public class ReceiptTrackerActivity extends AppCompatActivity {

    private static final String PREFS_NAME = "camlab_prefs";
    private static final String KEY_RECEIPTS = "receipts_ledger_json";

    private static final class ReceiptEntry {
        String id;
        String merchant;
        String date;
        double amount;
        long createdAt;

        JSONObject toJson() throws Exception {
            JSONObject o = new JSONObject();
            o.put("id", id);
            o.put("merchant", merchant);
            o.put("date", date);
            o.put("amount", amount);
            o.put("createdAt", createdAt);
            return o;
        }

        static ReceiptEntry fromJson(JSONObject o) {
            ReceiptEntry e = new ReceiptEntry();
            e.id = o.optString("id", String.valueOf(System.currentTimeMillis()));
            e.merchant = o.optString("merchant", "রসিদ");
            e.date = o.optString("date", "");
            e.amount = o.optDouble("amount", 0.0);
            e.createdAt = o.optLong("createdAt", System.currentTimeMillis());
            return e;
        }
    }

    private TextView tvTotalAmount;
    private TextView tvCountMeta;
    private TextView tvStatus;
    private TextView tvEmpty;
    private ProgressBar pbReceipt;
    private LinearLayout listContainer;

    private final List<ReceiptEntry> entries = new ArrayList<>();
    private final ExecutorService executor = Executors.newSingleThreadExecutor();

    private ActivityResultLauncher<Intent> cameraLauncher;
    private ActivityResultLauncher<String> galleryLauncher;
    private ActivityResultLauncher<String> cameraPermLauncher;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_receipt_tracker);

        tvTotalAmount = findViewById(R.id.tv_receipt_total_amount);
        tvCountMeta = findViewById(R.id.tv_receipt_count_meta);
        tvStatus = findViewById(R.id.tv_receipt_status);
        tvEmpty = findViewById(R.id.tv_receipt_empty);
        pbReceipt = findViewById(R.id.pb_receipt);
        listContainer = findViewById(R.id.receipt_list_container);

        cameraLauncher = registerForActivityResult(new ActivityResultContracts.StartActivityForResult(), res -> {
            if (res.getResultCode() == RESULT_OK && res.getData() != null && res.getData().getData() != null) {
                scanReceiptUri(res.getData().getData());
            }
        });

        galleryLauncher = registerForActivityResult(new ActivityResultContracts.GetContent(), uri -> {
            if (uri != null) scanReceiptUri(uri);
        });

        cameraPermLauncher = registerForActivityResult(new ActivityResultContracts.RequestPermission(), granted -> {
            if (granted) launchCamera();
            else Toast.makeText(this, "ক্যামেরা পারমিশন প্রয়োজন!", Toast.LENGTH_SHORT).show();
        });

        findViewById(R.id.btn_receipt_back).setOnClickListener(v -> finish());
        findViewById(R.id.btn_receipt_camera).setOnClickListener(v -> checkCameraAndLaunch());
        findViewById(R.id.btn_receipt_gallery).setOnClickListener(v -> galleryLauncher.launch("image/*"));
        findViewById(R.id.btn_receipt_manual).setOnClickListener(v ->
                showEditReceiptDialog("", todayStr(), "", null));
        findViewById(R.id.btn_receipt_export_csv).setOnClickListener(v -> exportReceiptsCsv());

        loadEntries();
        renderEntries();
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
        i.putExtra(InAppCameraActivity.EXTRA_SCAN_MODE, "ocr");
        cameraLauncher.launch(i);
    }

    private void scanReceiptUri(Uri uri) {
        pbReceipt.setVisibility(View.VISIBLE);
        tvStatus.setText("🧾 অফলাইন OCR দিয়ে রসিদ পড়া হচ্ছে...");
        executor.execute(() -> {
            Bitmap bmp = NativeImageUtils.loadBitmapSafe(this, uri, 1600);
            String ocrText = (bmp != null) ? NativeImageUtils.extractTextOCR(bmp) : "";
            String merchant = parseMerchant(ocrText);
            String date = parseDate(ocrText);
            double amount = parseTotalAmount(ocrText);
            String amtStr = amount > 0.0 ? String.format(Locale.US, "%.2f", amount) : "";

            runOnUiThread(() -> {
                pbReceipt.setVisibility(View.GONE);
                if (ocrText == null || ocrText.trim().isEmpty()) {
                    tvStatus.setText("রসিদের লেখা স্পষ্ট নয় — নিচে তথ্য পূরণ করুন");
                } else {
                    tvStatus.setText("✅ রসিদ স্ক্যান সম্পন্ন! তথ্য যাচাই করে সংরক্ষণ করুন");
                }
                showEditReceiptDialog(merchant, date, amtStr, ocrText);
            });
        });
    }

    private String parseMerchant(String text) {
        if (text == null || text.trim().isEmpty()) return "রসিদ / বিল";
        String[] lines = text.split("\\r?\\n");
        for (String line : lines) {
            String clean = line.trim();
            if (clean.length() < 3) continue;
            // Skip pure numeric/date/phone lines
            if (clean.matches("^[\\d\\s\\-/:.+()]+$")) continue;
            if (clean.toLowerCase(Locale.ROOT).startsWith("date")
                    || clean.toLowerCase(Locale.ROOT).startsWith("invoice")
                    || clean.toLowerCase(Locale.ROOT).startsWith("receipt")) {
                continue;
            }
            return clean.length() > 42 ? clean.substring(0, 42) : clean;
        }
        return "রসিদ / বিল";
    }

    private String parseDate(String text) {
        if (text != null && !text.isEmpty()) {
            Pattern p = Pattern.compile(
                    "(\\d{1,2}[/\\-.]\\d{1,2}[/\\-.]\\d{2,4}|\\d{4}[/\\-.]\\d{1,2}[/\\-.]\\d{1,2}|\\d{1,2}\\s+(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)[a-z]*[\\s,]+\\d{2,4})",
                    Pattern.CASE_INSENSITIVE
            );
            Matcher m = p.matcher(text);
            if (m.find()) {
                return m.group(1).trim();
            }
        }
        return todayStr();
    }

    private double parseTotalAmount(String text) {
        if (text == null || text.trim().isEmpty()) return 0.0;
        Pattern keywordLine = Pattern.compile("(?i)(grand\\s*total|net\\s*total|total|payable|amount|due|মোট|সর্বমোট|bdt|tk|৳|\\$)");
        Pattern numPattern = Pattern.compile("(\\d{1,3}(?:,\\d{3})*(?:\\.\\d{1,2})?|\\d+(?:\\.\\d{1,2})?)");

        double bestKeywordVal = 0.0;
        double bestFallbackVal = 0.0;

        String[] lines = text.split("\\r?\\n");
        for (String line : lines) {
            boolean hasKey = keywordLine.matcher(line).find();
            Matcher m = numPattern.matcher(line);
            while (m.find()) {
                String raw = m.group(1).replace(",", "");
                if (raw.length() > 9 && !raw.contains(".")) continue; // Skip phone/barcode numbers
                try {
                    double v = Double.parseDouble(raw);
                    if (v <= 0.0 || v > 99999999.0) continue;
                    if (hasKey && v >= bestKeywordVal) {
                        bestKeywordVal = v;
                    }
                    if (v > bestFallbackVal) {
                        bestFallbackVal = v;
                    }
                } catch (Exception ignored) {}
            }
        }
        return bestKeywordVal > 0.0 ? bestKeywordVal : bestFallbackVal;
    }

    private String todayStr() {
        return new SimpleDateFormat("dd/MM/yyyy", Locale.US).format(new Date());
    }

    private void showEditReceiptDialog(String merchantDef, String dateDef, String amountDef, String rawOcr) {
        float d = getResources().getDisplayMetrics().density;
        int pad = Math.round(16 * d);

        LinearLayout form = new LinearLayout(this);
        form.setOrientation(LinearLayout.VERTICAL);
        form.setPadding(pad, pad / 2, pad, pad / 2);

        TextView lblM = new TextView(this);
        lblM.setText("প্রতিষ্ঠান / শিরোনাম:");
        lblM.setTextColor(Color.parseColor("#334155"));
        lblM.setTextSize(12f);
        form.addView(lblM);

        EditText etMerchant = new EditText(this);
        etMerchant.setHint("যেমন: সুপারশপ / ফার্মেসি");
        etMerchant.setText(merchantDef);
        form.addView(etMerchant);

        TextView lblD = new TextView(this);
        lblD.setText("তারিখ:");
        lblD.setTextColor(Color.parseColor("#334155"));
        lblD.setTextSize(12f);
        lblD.setPadding(0, Math.round(8 * d), 0, 0);
        form.addView(lblD);

        EditText etDate = new EditText(this);
        etDate.setHint("dd/MM/yyyy");
        etDate.setText(dateDef);
        form.addView(etDate);

        TextView lblA = new TextView(this);
        lblA.setText("মোট টাকার পরিমাণ (৳):");
        lblA.setTextColor(Color.parseColor("#334155"));
        lblA.setTextSize(12f);
        lblA.setPadding(0, Math.round(8 * d), 0, 0);
        form.addView(lblA);

        EditText etAmount = new EditText(this);
        etAmount.setHint("0.00");
        etAmount.setInputType(InputType.TYPE_CLASS_NUMBER | InputType.TYPE_NUMBER_FLAG_DECIMAL);
        etAmount.setText(amountDef);
        form.addView(etAmount);

        if (rawOcr != null && !rawOcr.trim().isEmpty()) {
            TextView tvSnippet = new TextView(this);
            String shortTxt = rawOcr.trim().replaceAll("\\s+", " ");
            if (shortTxt.length() > 140) shortTxt = shortTxt.substring(0, 140) + "...";
            tvSnippet.setText("OCR সারাংশ: " + shortTxt);
            tvSnippet.setTextColor(Color.parseColor("#64748B"));
            tvSnippet.setTextSize(11f);
            tvSnippet.setPadding(0, Math.round(8 * d), 0, 0);
            form.addView(tvSnippet);
        }

        new AlertDialog.Builder(this)
                .setTitle("🧾 রসিদ / খরচ যোগ করুন")
                .setView(form)
                .setPositiveButton("সংরক্ষণ", (dialog, which) -> {
                    String merch = etMerchant.getText().toString().trim();
                    if (merch.isEmpty()) merch = "রসিদ / বিল";
                    String dt = etDate.getText().toString().trim();
                    if (dt.isEmpty()) dt = todayStr();
                    double amt = 0.0;
                    try {
                        String rawAmt = etAmount.getText().toString().trim().replace(",", "");
                        if (!rawAmt.isEmpty()) amt = Double.parseDouble(rawAmt);
                    } catch (Exception ignored) {}

                    ReceiptEntry entry = new ReceiptEntry();
                    entry.id = "rcp_" + System.currentTimeMillis();
                    entry.merchant = merch;
                    entry.date = dt;
                    entry.amount = amt;
                    entry.createdAt = System.currentTimeMillis();
                    entries.add(0, entry);
                    saveEntries();
                    renderEntries();
                    Toast.makeText(this, "✅ রসিদ খরচের তালিকায় যুক্ত হয়েছে!", Toast.LENGTH_SHORT).show();
                })
                .setNegativeButton("বাতিল", null)
                .show();
    }

    private void loadEntries() {
        entries.clear();
        SharedPreferences prefs = getSharedPreferences(PREFS_NAME, MODE_PRIVATE);
        String raw = prefs.getString(KEY_RECEIPTS, "[]");
        try {
            JSONArray arr = new JSONArray(raw);
            for (int i = 0; i < arr.length(); i++) {
                JSONObject o = arr.optJSONObject(i);
                if (o != null) entries.add(ReceiptEntry.fromJson(o));
            }
        } catch (Exception ignored) {}
    }

    private void saveEntries() {
        try {
            JSONArray arr = new JSONArray();
            for (ReceiptEntry e : entries) {
                arr.put(e.toJson());
            }
            getSharedPreferences(PREFS_NAME, MODE_PRIVATE)
                    .edit().putString(KEY_RECEIPTS, arr.toString()).apply();
        } catch (Exception ignored) {}
    }

    private void renderEntries() {
        listContainer.removeAllViews();
        double total = 0.0;
        for (ReceiptEntry e : entries) total += e.amount;

        tvTotalAmount.setText(String.format(Locale.US, "৳ %.2f", total));
        tvCountMeta.setText(entries.size() + "টি সংরক্ষিত রসিদ");

        if (entries.isEmpty()) {
            tvEmpty.setVisibility(View.VISIBLE);
            return;
        }
        tvEmpty.setVisibility(View.GONE);

        float d = getResources().getDisplayMetrics().density;
        for (int i = 0; i < entries.size(); i++) {
            final ReceiptEntry entry = entries.get(i);
            LinearLayout card = new LinearLayout(this);
            card.setOrientation(LinearLayout.HORIZONTAL);
            card.setGravity(Gravity.CENTER_VERTICAL);
            card.setBackgroundResource(R.drawable.bg_card);
            int pad = Math.round(12 * d);
            card.setPadding(pad, pad, pad, pad);
            LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                    LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
            lp.bottomMargin = Math.round(8 * d);
            card.setLayoutParams(lp);

            TextView icon = new TextView(this);
            icon.setText("🧾");
            icon.setTextSize(20f);
            icon.setGravity(Gravity.CENTER);
            icon.setBackgroundResource(R.drawable.bg_icon_circle);
            LinearLayout.LayoutParams ilp = new LinearLayout.LayoutParams(Math.round(42 * d), Math.round(42 * d));
            ilp.rightMargin = Math.round(10 * d);
            icon.setLayoutParams(ilp);
            card.addView(icon);

            LinearLayout info = new LinearLayout(this);
            info.setOrientation(LinearLayout.VERTICAL);
            info.setLayoutParams(new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f));

            TextView tvMerch = new TextView(this);
            tvMerch.setText(entry.merchant);
            tvMerch.setTextColor(Color.parseColor("#0F172A"));
            tvMerch.setTextSize(14f);
            tvMerch.setTypeface(null, Typeface.BOLD);
            info.addView(tvMerch);

            TextView tvDate = new TextView(this);
            tvDate.setText("📅 " + entry.date);
            tvDate.setTextColor(Color.parseColor("#64748B"));
            tvDate.setTextSize(11.5f);
            info.addView(tvDate);
            card.addView(info);

            TextView tvAmt = new TextView(this);
            tvAmt.setText(String.format(Locale.US, "৳ %.2f", entry.amount));
            tvAmt.setTextColor(Color.parseColor("#00896C"));
            tvAmt.setTextSize(14.5f);
            tvAmt.setTypeface(null, Typeface.BOLD);
            tvAmt.setPadding(Math.round(6 * d), 0, Math.round(8 * d), 0);
            card.addView(tvAmt);

            TextView btnDel = new TextView(this);
            btnDel.setText("🗑️");
            btnDel.setTextSize(16f);
            btnDel.setPadding(Math.round(6 * d), Math.round(6 * d), Math.round(4 * d), Math.round(6 * d));
            btnDel.setOnClickListener(v -> {
                entries.remove(entry);
                saveEntries();
                renderEntries();
                Toast.makeText(this, "রসিদ মুছে ফেলা হয়েছে", Toast.LENGTH_SHORT).show();
            });
            card.addView(btnDel);

            listContainer.addView(card);
        }
    }

    private void exportReceiptsCsv() {
        if (entries.isEmpty()) {
            Toast.makeText(this, "এক্সপোর্ট করার জন্য কোনো রসিদ নেই!", Toast.LENGTH_SHORT).show();
            return;
        }
        StringBuilder sb = new StringBuilder();
        sb.append("Date\tMerchant\tAmount (BDT)\n");
        double total = 0.0;
        for (ReceiptEntry e : entries) {
            total += e.amount;
            String cleanMerch = e.merchant.replace("\t", " ").replace("\n", " ");
            sb.append(e.date).append("\t")
              .append(cleanMerch).append("\t")
              .append(String.format(Locale.US, "%.2f", e.amount)).append("\n");
        }
        sb.append("TOTAL\t").append(entries.size()).append(" Receipts\t")
          .append(String.format(Locale.US, "%.2f", total)).append("\n");

        final String tableText = sb.toString();
        executor.execute(() -> {
            try {
                String fname = DocumentStore.getDocNamePrefix(this) + "Expenses_" + System.currentTimeMillis() + ".csv";
                File csv = NativePdfUtils.exportToExcelCsv(this, tableText, fname);
                runOnUiThread(() -> {
                    Toast.makeText(this, "✅ Excel CSV সেভ হয়েছে: Downloads/camlab/" + fname, Toast.LENGTH_LONG).show();
                    if (csv != null) {
                        NativePdfUtils.shareFile(this, csv, "text/csv");
                    }
                });
            } catch (Exception e) {
                runOnUiThread(() -> Toast.makeText(this, "CSV এক্সপোর্ট ব্যর্থ: " + e.getMessage(), Toast.LENGTH_SHORT).show());
            }
        });
    }

    @Override
    protected void onDestroy() {
        super.onDestroy();
        executor.shutdown();
    }
}
