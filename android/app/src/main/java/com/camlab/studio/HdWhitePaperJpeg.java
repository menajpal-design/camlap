package com.camlab.studio;

import android.app.ActivityManager;
import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.ColorSpace;
import android.graphics.Matrix;
import android.media.ExifInterface;
import android.os.Build;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.OutputStream;
import java.util.function.BooleanSupplier;

final class HdWhitePaperJpeg {
    static final class Result {
        final File file;
        final int width, height;
        final long bytes;

        Result(File file, int width, int height) {
            this.file = file;
            this.width = width;
            this.height = height;
            this.bytes = file.length();
        }
    }

    static final class Rejected extends IOException {
        final HdWhitePaperPolicy.Availability reason;

        Rejected(HdWhitePaperPolicy.Availability reason) {
            super(reason.name());
            this.reason = reason;
        }
    }

    private HdWhitePaperJpeg() {}

    static int orientation(File source) throws IOException {
        int orientation = new ExifInterface(source.getAbsolutePath())
                .getAttributeInt(ExifInterface.TAG_ORIENTATION, ExifInterface.ORIENTATION_NORMAL);
        if (orientation == ExifInterface.ORIENTATION_UNDEFINED) return ExifInterface.ORIENTATION_NORMAL;
        if (orientation < 1 || orientation > 8) throw new IOException("Invalid EXIF orientation");
        return orientation;
    }

    static Result render(Context context, File source, long stagedBytes, int stagedWidth, int stagedHeight,
                         BooleanSupplier current) throws IOException {
        if (!current.getAsBoolean() || !source.isFile() || source.length() != stagedBytes)
            throw new Rejected(HdWhitePaperPolicy.Availability.SOURCE_MISSING);
        BitmapFactory.Options bounds = new BitmapFactory.Options();
        bounds.inJustDecodeBounds = true;
        BitmapFactory.decodeFile(source.getAbsolutePath(), bounds);
        HdWhitePaperPolicy.Availability basic = HdWhitePaperPolicy.availability(true, false, false,
                false, bounds.outMimeType, bounds.outWidth, bounds.outHeight);
        if (basic != HdWhitePaperPolicy.Availability.READY) throw new Rejected(basic);
        if (stagedWidth != bounds.outWidth || stagedHeight != bounds.outHeight)
            throw new Rejected(HdWhitePaperPolicy.Availability.SOURCE_MISSING);
        int orientation = orientation(source);
        int width = HdWhitePaperPolicy.outputWidth(stagedWidth, stagedHeight, orientation);
        int height = HdWhitePaperPolicy.outputHeight(stagedWidth, stagedHeight, orientation);
        long needed = HdWhitePaperPolicy.workingBytes(stagedWidth, stagedHeight, orientation);
        if (needed > availableBudget(context)) throw new Rejected(HdWhitePaperPolicy.Availability.MEMORY);

        Bitmap bitmap = null;
        File output = null;
        boolean ready = false;
        try {
            BitmapFactory.Options decode = new BitmapFactory.Options();
            decode.inScaled = false;
            decode.inSampleSize = 1;
            decode.inMutable = true;
            decode.inPreferredConfig = Bitmap.Config.ARGB_8888;
            if (Build.VERSION.SDK_INT >= 26) decode.inPreferredColorSpace = ColorSpace.get(ColorSpace.Named.SRGB);
            bitmap = BitmapFactory.decodeFile(source.getAbsolutePath(), decode);
            if (bitmap == null || bitmap.getWidth() != stagedWidth || bitmap.getHeight() != stagedHeight
                    || bitmap.getConfig() != Bitmap.Config.ARGB_8888 || !bitmap.isMutable())
                throw new IOException("Could not decode original pixels at their original size");
            if (!current.getAsBoolean()) throw new IOException("Export stopped");

            // Work in the source bitmap's mutable pixels: a small estimate and one full scan line
            // are allocated, not a second copy (except for proper EXIF rotation at the end).
            double scale = Math.min(1.0, 680.0 / Math.max(stagedWidth, stagedHeight));
            int sw = Math.max(1, (int) Math.round(stagedWidth * scale));
            int sh = Math.max(1, (int) Math.round(stagedHeight * scale));
            int[] samples = new int[sw * sh];
            Bitmap small = Bitmap.createScaledBitmap(bitmap, sw, sh, true);
            try {
                small.getPixels(samples, 0, sw, 0, 0, sw, sh);
            } finally {
                if (small != bitmap) small.recycle();
            }
            final Bitmap input = bitmap;
            HdWhitePaperPolicy.whitenRows(stagedWidth, stagedHeight, samples, sw, sh,
                    new HdWhitePaperPolicy.Pixels() {
                        @Override public void readRow(int y, int[] row) {
                            input.getPixels(row, 0, stagedWidth, 0, y, stagedWidth, 1);
                        }
                        @Override public void writeRow(int y, int[] row) {
                            input.setPixels(row, 0, stagedWidth, 0, y, stagedWidth, 1);
                        }
                    }, current);

            if (orientation != 1) {
                int[] m = HdWhitePaperPolicy.orientationMatrix(orientation);
                Matrix matrix = new Matrix();
                matrix.setValues(new float[]{ m[0], m[1], 0, m[2], m[3], 0, 0, 0, 1 });
                Bitmap upright = Bitmap.createBitmap(bitmap, 0, 0, stagedWidth, stagedHeight, matrix, false);
                if (upright != bitmap) {
                    bitmap.recycle();
                    bitmap = upright;
                }
            }
            if (!current.getAsBoolean() || bitmap.getWidth() != width || bitmap.getHeight() != height)
                throw new IOException("Unexpected original-resolution output dimensions");
            output = File.createTempFile("white-paper-original-size-", ".jpg", source.getParentFile());
            try (OutputStream stream = new SizeLimitedStream(new FileOutputStream(output))) {
                if (!bitmap.compress(Bitmap.CompressFormat.JPEG, 95, stream)) throw new IOException("JPEG encoding failed");
            }
            BitmapFactory.Options check = new BitmapFactory.Options();
            check.inJustDecodeBounds = true;
            BitmapFactory.decodeFile(output.getAbsolutePath(), check);
            if (!current.getAsBoolean() || output.length() <= 0 || check.outWidth != width || check.outHeight != height
                    || !"image/jpeg".equals(check.outMimeType)) throw new IOException("Could not verify encoded output");
            ready = true;
            return new Result(output, width, height);
        } catch (OutOfMemoryError insufficient) {
            throw new Rejected(HdWhitePaperPolicy.Availability.MEMORY);
        } finally {
            if (bitmap != null) bitmap.recycle();
            if (!ready && output != null) output.delete();
        }
    }

    private static long availableBudget(Context context) {
        Runtime runtime = Runtime.getRuntime();
        long freeHeap = runtime.maxMemory() - (runtime.totalMemory() - runtime.freeMemory());
        ActivityManager manager = (ActivityManager) context.getSystemService(Context.ACTIVITY_SERVICE);
        if (manager == null) return Math.max(0, freeHeap - 16L * 1024L * 1024L);
        ActivityManager.MemoryInfo memory = new ActivityManager.MemoryInfo();
        manager.getMemoryInfo(memory);
        if (memory.lowMemory) return 0;
        long systemHeadroom = Math.max(0L, memory.availMem - memory.threshold);
        return Math.max(0L, Math.min(systemHeadroom / 2, freeHeap - 16L * 1024L * 1024L));
    }

    private static final class SizeLimitedStream extends OutputStream {
        private final OutputStream out;
        private long count;

        SizeLimitedStream(OutputStream out) { this.out = out; }

        private void allow(int amount) throws IOException {
            if (amount > EncodedScanStaging.MAX_SOURCE_BYTES - count) throw new IOException("JPEG exceeds output cap");
            count += amount;
        }

        @Override public void write(int b) throws IOException { allow(1); out.write(b); }
        @Override public void write(byte[] b, int off, int len) throws IOException { allow(len); out.write(b, off, len); }
        @Override public void flush() throws IOException { out.flush(); }
        @Override public void close() throws IOException { out.close(); }
    }
}
