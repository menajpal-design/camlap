package com.camlab.pdfnoticeqa;

import android.app.Activity;
import android.app.Instrumentation;
import android.graphics.Color;
import android.graphics.RectF;
import android.graphics.pdf.PdfRenderer;
import android.graphics.pdf.component.HighlightAnnotation;
import android.os.Bundle;
import android.os.ParcelFileDescriptor;
import java.io.File;
import java.io.FileInputStream;
import java.security.MessageDigest;
import java.util.Arrays;
import java.util.List;

/** Synthetic-only framework probe: no browser, app data, or arbitrary-document API. */
public final class Probe extends Instrumentation {
    @Override public void onCreate(Bundle arguments) {
        super.onCreate(arguments);
        start();
    }

    private static void need(boolean ok, String message) throws Exception {
        if (!ok) throw new IllegalStateException(message);
    }

    private static byte[] hash(File file) throws Exception {
        try (FileInputStream stream = new FileInputStream(file)) {
            return MessageDigest.getInstance("SHA-256").digest(stream.readAllBytes());
        }
    }

    @Override public void onStart() {
        Bundle outcome = new Bundle();
        try {
            File dir = getTargetContext().getFilesDir();
            File source = new File(dir, "synthetic.pdf");
            File copy = new File(dir, "highlight-copy.pdf");
            need(source.isFile() && source.length() > 128 && source.length() < 65_536, "incorrect source fixture");
            need(copy.createNewFile(), "refusing an existing output file");
            byte[] sourceSha = hash(source);
            // The renderer takes ownership of input/output descriptors; source is never opened writable.
            try (PdfRenderer renderer = new PdfRenderer(
                    ParcelFileDescriptor.open(source, ParcelFileDescriptor.MODE_READ_ONLY))) {
                need(renderer.getPageCount() == 2 && renderer.getPdfFormType() == PdfRenderer.PDF_FORM_TYPE_NONE,
                        "unexpected fixture document");
                int id;
                try (PdfRenderer.Page page = renderer.openPage(1)) {
                    need(page.getWidth() == 320 && page.getHeight() == 420, "unexpected source geometry");
                    HighlightAnnotation highlight = new HighlightAnnotation(List.of(new RectF(48, 71, 168, 92)));
                    highlight.setColor(Color.YELLOW);
                    id = page.addPageAnnotation(highlight);
                    need(id >= 0, "framework declined a native highlight");
                }
                renderer.write(ParcelFileDescriptor.open(copy,
                        ParcelFileDescriptor.MODE_WRITE_ONLY | ParcelFileDescriptor.MODE_TRUNCATE), false);
                outcome.putInt("highlightId", id);
            }
            need(Arrays.equals(sourceSha, hash(source)), "immutable source was altered");
            need(copy.length() > 128 && copy.length() < 256 * 1024, "unexpected output length");
            outcome.putString("verdict", "SYNTHETIC_NATIVE_HIGHLIGHT_WRITTEN");
            finish(Activity.RESULT_OK, outcome);
        } catch (Throwable err) {
            outcome.putString("verdict", err.getClass().getName() + ": " + err.getMessage());
            finish(Activity.RESULT_CANCELED, outcome);
        }
    }
}
