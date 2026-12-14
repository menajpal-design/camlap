package com.camlab.studio;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.DashPathEffect;
import android.graphics.Matrix;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.PointF;
import android.graphics.Rect;
import android.graphics.RectF;
import android.media.ExifInterface;
import android.net.Uri;

import com.google.android.gms.tasks.Tasks;
import com.google.mlkit.vision.common.InputImage;
import com.google.mlkit.vision.face.Face;
import com.google.mlkit.vision.face.FaceDetection;
import com.google.mlkit.vision.face.FaceDetector;
import com.google.mlkit.vision.face.FaceDetectorOptions;
import com.google.mlkit.vision.face.FaceLandmark;
import com.google.mlkit.vision.segmentation.Segmentation;
import com.google.mlkit.vision.segmentation.SegmentationMask;
import com.google.mlkit.vision.segmentation.Segmenter;
import com.google.mlkit.vision.segmentation.selfie.SelfieSegmenterOptions;
import com.google.mlkit.vision.text.Text;
import com.google.mlkit.vision.text.TextRecognition;
import com.google.mlkit.vision.text.TextRecognizer;
import com.google.mlkit.vision.text.latin.TextRecognizerOptions;

import org.opencv.android.OpenCVLoader;
import org.opencv.android.Utils;
import org.opencv.core.Core;
import org.opencv.core.CvType;
import org.opencv.core.Mat;
import org.opencv.core.MatOfPoint;
import org.opencv.core.MatOfPoint2f;
import org.opencv.core.Point;
import org.opencv.core.Size;
import org.opencv.imgproc.Imgproc;

import java.io.InputStream;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Comparator;
import java.util.List;

public final class NativeImageUtils {

    private static volatile boolean openCvReady = false;

    private NativeImageUtils() {}

    public static synchronized boolean ensureOpenCV() {
        if (!openCvReady) {
            try {
                openCvReady = OpenCVLoader.initLocal();
            } catch (Throwable ignored) {
                openCvReady = false;
            }
        }
        return openCvReady;
    }

    public static final class PortraitInfo {
        public boolean faceDetected;
        public boolean humanDetected;
        public float centerX;
        public float crownY;
        public int faceCount;
        public float chinY;
        public float faceWidth;
        public float tiltDeg;
        public boolean isFemale;
        public String genderLabelBn = "ছেলে / পুরুষ";
        public String attireLabelBn = "সাধারণ পোশাক (স্যুট দিন)";
        public boolean needsSuit = true;
    }

    /**
     * Load image safely from Uri with EXIF orientation applied and OOM protection.
     */
    public static Bitmap loadBitmapSafe(Context ctx, Uri uri, int maxDim) {
        Bitmap owned = null;
        try {
            BitmapFactory.Options bounds = new BitmapFactory.Options();
            bounds.inJustDecodeBounds = true;
            try (InputStream is = ctx.getContentResolver().openInputStream(uri)) {
                if (is == null) return null;
                BitmapFactory.decodeStream(is, null, bounds);
            }
            BitmapFactory.Options opts = new BitmapFactory.Options();
            opts.inSampleSize = ScanImageGeometry.sampleSize(bounds.outWidth, bounds.outHeight, maxDim);
            opts.inPreferredConfig = Bitmap.Config.ARGB_8888;
            opts.inScaled = false;
            try (InputStream is = ctx.getContentResolver().openInputStream(uri)) {
                if (is == null) return null;
                owned = BitmapFactory.decodeStream(is, null, opts);
            }
            if (owned == null) return null;

            // Scale before EXIF correction: the extra transform allocation is never larger than the preview.
            int[] size = ScanImageGeometry.resized(owned.getWidth(), owned.getHeight(), maxDim);
            if (size[0] != owned.getWidth() || size[1] != owned.getHeight()) {
                Bitmap reduced = Bitmap.createScaledBitmap(owned, size[0], size[1], true);
                if (reduced != owned) owned.recycle();
                owned = reduced;
            }
            int orientation = ExifInterface.ORIENTATION_NORMAL;
            try (InputStream exifStream = ctx.getContentResolver().openInputStream(uri)) {
                if (exifStream != null) {
                    orientation = ScanImageGeometry.normalize(new ExifInterface(exifStream)
                            .getAttributeInt(ExifInterface.TAG_ORIENTATION, ExifInterface.ORIENTATION_NORMAL));
                }
            } catch (Exception ignored) { /* Formats without EXIF keep the decoded pixel orientation. */ }

            if (orientation != ExifInterface.ORIENTATION_NORMAL) {
                int[] m = ScanImageGeometry.matrix(orientation);
                Matrix matrix = new Matrix();
                matrix.setValues(new float[]{m[0], m[1], 0, m[2], m[3], 0, 0, 0, 1});
                Bitmap oriented = Bitmap.createBitmap(owned, 0, 0, owned.getWidth(), owned.getHeight(), matrix, false);
                if (oriented != owned) owned.recycle();
                owned = oriented;
            }
            Bitmap result = owned;
            owned = null;
            return result;
        } catch (Exception | OutOfMemoryError e) {
            return null;
        } finally {
            if (owned != null) owned.recycle();
        }
    }

    public static Bitmap rotateBitmap(Bitmap src, float degrees) {
        if (src == null || Math.abs(degrees % 360f) < 0.2f) return src;
        Matrix m = new Matrix();
        m.postRotate(degrees);
        return Bitmap.createBitmap(src, 0, 0, src.getWidth(), src.getHeight(), m, true);
    }

    /**
     * AI Biometric Analyzer backed by Bundled Google ML Kit Neural Face Detector:
     * Accurately locates face bounding box, eyes, chin, head tilt, Male/Female hair cues, and attire.
     */
    public static PortraitInfo analyzePortrait(Bitmap src) {
        PortraitInfo info = new PortraitInfo();
        if (src == null) return info;

        int w = src.getWidth();
        int h = src.getHeight();
        float cx = w * 0.5f;
        float top = h * 0.16f;
        float bot = h * 0.62f;
        float faceW = w * 0.38f;

        try {
            FaceDetectorOptions opts = new FaceDetectorOptions.Builder()
                    .setPerformanceMode(FaceDetectorOptions.PERFORMANCE_MODE_ACCURATE)
                    .setLandmarkMode(FaceDetectorOptions.LANDMARK_MODE_ALL)
                    .setMinFaceSize(0.12f)
                    .build();
            FaceDetector detector = FaceDetection.getClient(opts);
            InputImage image = InputImage.fromBitmap(src, 0);
            List<Face> faces;
            try {
                faces = Tasks.await(detector.process(image));
            } finally {
                detector.close();
            }
            info.faceCount = faces == null ? 0 : faces.size();

            if (faces != null && !faces.isEmpty()) {
                Face best = faces.get(0);
                Rect bb = best.getBoundingBox();
                info.faceDetected = true;
                info.humanDetected = true;
                faceW = Math.max(40f, bb.width());
                cx = bb.exactCenterX();

                FaceLandmark leftEye = best.getLandmark(FaceLandmark.LEFT_EYE);
                FaceLandmark rightEye = best.getLandmark(FaceLandmark.RIGHT_EYE);
                if (leftEye != null && rightEye != null) {
                    cx = (leftEye.getPosition().x + rightEye.getPosition().x) * 0.5f;
                }

                // Neural box top is forehead/brow level; lift cleanly above hair crown (~28% of face height)
                float boxH = Math.max(40f, bb.height());
                top = Math.max(0f, bb.top - boxH * 0.26f);
                bot = Math.min(h, bb.bottom + boxH * 0.05f);
                info.tiltDeg = best.getHeadEulerAngleZ();
            }
        } catch (Exception ignored) {}

        // Dual-stage Human Detector: if neural face box wasn't triggered (e.g. far shot or sunglasses),
        // locate human silhouette bounds via ML Kit Selfie Segmentation.
        if (!info.faceDetected) {
            try {
                SelfieSegmenterOptions sOpts = new SelfieSegmenterOptions.Builder()
                        .setDetectorMode(SelfieSegmenterOptions.SINGLE_IMAGE_MODE)
                        .build();
                Segmenter seg = Segmentation.getClient(sOpts);
                SegmentationMask mask = Tasks.await(seg.process(InputImage.fromBitmap(src, 0)));
                seg.close();
                int mw = mask.getWidth(), mh = mask.getHeight();
                ByteBuffer buf = mask.getBuffer();
                buf.rewind();
                float[] conf = new float[mw * mh];
                buf.asFloatBuffer().get(conf);
                int minX = mw, maxX = -1, minY = mh, maxY = -1, fgCount = 0;
                for (int y = 0; y < mh; y++) {
                    for (int x = 0; x < mw; x++) {
                        if (conf[y * mw + x] > 0.55f) {
                            fgCount++;
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;
                        }
                    }
                }
                if (fgCount > mw * mh * 0.05f && maxX > minX && maxY > minY) {
                    info.humanDetected = true;
                    float sx = (float) w / mw, sy = (float) h / mh;
                    cx = ((minX + maxX) * 0.5f) * sx;
                    top = Math.max(0f, minY * sy);
                    float humanH = (maxY - minY) * sy;
                    bot = Math.min(h, top + humanH * 0.44f);
                    faceW = Math.max(40f, (maxX - minX) * sx * 0.52f);
                }
            } catch (Exception ignored) {}
        }

        // Analyze downscaled copy for Male/Female side hair & Attire chest colors
        int sw = 240;
        float s = Math.min(1f, (float) sw / Math.max(w, h));
        int dw = Math.max(40, Math.round(w * s));
        int dh = Math.max(40, Math.round(h * s));
        Bitmap small = Bitmap.createScaledBitmap(src, dw, dh, true);
        int[] px = new int[dw * dh];
        small.getPixels(px, 0, dw, 0, 0, dw, dh);

        int bg = px[2 * dw + 2];
        int bgR = Color.red(bg), bgG = Color.green(bg), bgB = Color.blue(bg);

        float scx = cx * s, sfW = faceW * s, sTop = top * s, sChin = bot * s;
        int hairSide = 0, hairTot = 0;
        int sy1 = Math.max(0, Math.round(sTop + (sChin - sTop) * 0.45f));
        int sy2 = Math.min(dh - 1, Math.round(sChin + sfW * 0.34f));
        int lx1 = Math.max(0, Math.round(scx - sfW * 0.90f));
        int lx2 = Math.max(0, Math.round(scx - sfW * 0.50f));
        int rx1 = Math.min(dw - 1, Math.round(scx + sfW * 0.50f));
        int rx2 = Math.min(dw - 1, Math.round(scx + sfW * 0.90f));

        for (int y = sy1; y <= sy2; y += 2) {
            for (int x = lx1; x <= lx2; x += 2) {
                hairTot++;
                if (isDarkNonBg(px[y * dw + x], bgR, bgG, bgB)) hairSide++;
            }
            for (int x = rx1; x <= rx2; x += 2) {
                hairTot++;
                if (isDarkNonBg(px[y * dw + x], bgR, bgG, bgB)) hairSide++;
            }
        }
        info.isFemale = (hairSide / Math.max(1f, (float) hairTot)) > 0.32f;
        info.genderLabelBn = info.isFemale ? "মেয়ে / নারী" : "ছেলে / পুরুষ";

        int chestY1 = Math.min(dh - 2, Math.round(sChin + sfW * 0.16f));
        int chestY2 = Math.min(dh - 1, Math.round(sChin + sfW * 0.65f));
        int darkChest = 0, brightChest = 0, chestTot = 0;
        for (int y = chestY1; y <= chestY2; y += 2) {
            for (int x = Math.max(0, Math.round(scx - sfW * 0.7f)); x <= Math.min(dw - 1, Math.round(scx + sfW * 0.7f)); x += 2) {
                int col = px[y * dw + x];
                int lum = (Color.red(col) * 299 + Color.green(col) * 587 + Color.blue(col) * 114) / 1000;
                chestTot++;
                if (lum < 75) darkChest++;
                else if (lum > 185) brightChest++;
            }
        }
        if (darkChest > chestTot * 0.45f) {
            info.attireLabelBn = "ফরমাল স্যুট / ডার্ক পোশাক ✓";
            info.needsSuit = false;
        } else if (brightChest > chestTot * 0.5f) {
            info.attireLabelBn = "সাদা / হালকা ফরমাল শার্ট ✓";
            info.needsSuit = false;
        } else {
            info.attireLabelBn = "ক্যাজুয়াল পোশাক (অটো স্যুট দিন)";
            info.needsSuit = true;
        }

        info.centerX = cx;
        info.crownY = top;
        info.chinY = bot;
        info.faceWidth = faceW;
        return info;
    }

    private static boolean isDarkNonBg(int col, int bgR, int bgG, int bgB) {
        int r = Color.red(col), g = Color.green(col), b = Color.blue(col);
        double lum = 0.299 * r + 0.587 * g + 0.114 * b;
        double distBg = Math.hypot(r - bgR, Math.hypot(g - bgG, b - bgB));
        return lum < 115 && distBg > 28;
    }

    /**
     * Hybrid AI Human Cutout: Google ML Kit Selfie Segmentation (raw high-res mask)
     * refined with OpenCV C++ GrabCut (GMM foreground/background graph-cut),
     * core face/neck protection, Gaussian alpha feathering & color-spill removal.
     * Returns transparent ARGB_8888 Bitmap containing ONLY the person.
     */
    public static Bitmap extractForegroundCutoutAI(Bitmap src, PortraitInfo info) {
        return extractForegroundCutoutAI(src, info, false);
    }

    static Bitmap extractPassportCutout(Bitmap src, PortraitInfo info) {
        if (src == null || info == null || info.faceCount != 1) return null;
        int w = src.getWidth(), h = src.getHeight();
        if ((long) w * h > 4_000_000L) return null;
        Bitmap cutout = null;
        try {
            SelfieSegmenterOptions opts = new SelfieSegmenterOptions.Builder()
                    .setDetectorMode(SelfieSegmenterOptions.SINGLE_IMAGE_MODE).enableRawSizeMask().build();
            Segmenter segmenter = Segmentation.getClient(opts);
            SegmentationMask response;
            try {
                response = Tasks.await(segmenter.process(InputImage.fromBitmap(src, 0)));
            } finally {
                segmenter.close();
            }
            int mw = response.getWidth(), mh = response.getHeight();
            if (!PassportPortraitMask.maskSize(mw, mh)) return null;
            ByteBuffer buffer = response.getBuffer().duplicate().order(ByteOrder.nativeOrder());
            buffer.rewind();
            if (buffer.remaining() != (long) mw * mh * 4L) return null;
            float[] confidence = new float[mw * mh];
            buffer.asFloatBuffer().get(confidence);
            if (!PassportPortraitMask.usable(confidence, mw, mh, info.faceCount, info.centerX / w,
                    info.crownY / h, info.chinY / h, info.faceWidth / w)) return null;
            cutout = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888);
            int[] row = new int[w];
            for (int y = 0; y < h; y++) {
                src.getPixels(row, 0, w, 0, y, w, 1);
                for (int x = 0; x < w; x++) {
                    float alpha = PassportPortraitMask.sample(confidence, mw, mh, (x + .5f) / w, (y + .5f) / h);
                    row[x] = PassportPortraitMask.withMask(row[x], alpha);
                }
                cutout.setPixels(row, 0, w, 0, y, w, 1);
            }
            Bitmap result = cutout;
            cutout = null;
            return result;
        } catch (Exception | OutOfMemoryError failure) {
            return null;
        } finally {
            if (cutout != null) cutout.recycle();
        }
    }

    static Bitmap extractForegroundCutoutAI(Bitmap src, PortraitInfo info, boolean preserveRgb) {
        if (src == null) return null;
        int w = src.getWidth();
        int h = src.getHeight();
        float[] mlAlpha = new float[w * h];
        boolean hasMlMask = false;

        try {
            SelfieSegmenterOptions opts = new SelfieSegmenterOptions.Builder()
                    .setDetectorMode(SelfieSegmenterOptions.SINGLE_IMAGE_MODE)
                    .enableRawSizeMask()
                    .build();
            Segmenter segmenter = Segmentation.getClient(opts);
            SegmentationMask mask;
            try {
                mask = Tasks.await(segmenter.process(InputImage.fromBitmap(src, 0)));
            } finally {
                segmenter.close();
            }

            int mw = mask.getWidth();
            int mh = mask.getHeight();
            ByteBuffer buf = mask.getBuffer();
            buf.rewind();
            buf.order(ByteOrder.nativeOrder());
            float[] conf = new float[mw * mh];
            buf.asFloatBuffer().get(conf);

            float maxC = 0f;
            for (int i = 0; i < conf.length; i += Math.max(1, conf.length / 200)) {
                if (!Float.isNaN(conf[i]) && conf[i] <= 1.05f && conf[i] > maxC) maxC = conf[i];
            }
            if (maxC > 0.15f) {
                hasMlMask = true;
                for (int y = 0; y < h; y++) {
                    float fy = ((y + 0.5f) * mh / h) - 0.5f;
                    int y0 = Math.max(0, Math.min(mh - 1, (int) Math.floor(fy)));
                    int y1 = Math.max(0, Math.min(mh - 1, y0 + 1));
                    float wy = Math.max(0f, fy - y0);
                    for (int x = 0; x < w; x++) {
                        float fx = ((x + 0.5f) * mw / w) - 0.5f;
                        int x0 = Math.max(0, Math.min(mw - 1, (int) Math.floor(fx)));
                        int x1 = Math.max(0, Math.min(mw - 1, x0 + 1));
                        float wx = Math.max(0f, fx - x0);
                        float c00 = conf[y0 * mw + x0], c10 = conf[y0 * mw + x1];
                        float c01 = conf[y1 * mw + x0], c11 = conf[y1 * mw + x1];
                        float c = (c00 * (1f - wx) + c10 * wx) * (1f - wy) + (c01 * (1f - wx) + c11 * wx) * wy;
                        mlAlpha[y * w + x] = Math.max(0f, Math.min(1f, c));
                    }
                }
            }
        } catch (Exception ignored) {}

        // Do not apply a guessed cutout when neither ML nor face detection found a person.
        if (preserveRgb && !hasMlMask && (info == null || !info.faceDetected)) return null;

        // Stage 2: OpenCV C++ GrabCut refinement (either refines ML Kit mask or performs full Cutout from FaceBox)
        float[] finalAlpha = new float[w * h];
        if (hasMlMask) {
            System.arraycopy(mlAlpha, 0, finalAlpha, 0, mlAlpha.length);
        }

        if (ensureOpenCV()) {
            try {
                int maxGcDim = 340;
                float gcScale = Math.min(1f, (float) maxGcDim / Math.max(w, h));
                int gw = Math.max(48, Math.round(w * gcScale));
                int gh = Math.max(48, Math.round(h * gcScale));
                Bitmap smallBmp = Bitmap.createScaledBitmap(src, gw, gh, true);

                Mat rgba = new Mat();
                Utils.bitmapToMat(smallBmp, rgba);
                Mat rgb = new Mat();
                Imgproc.cvtColor(rgba, rgb, Imgproc.COLOR_RGBA2RGB);

                Mat gcMask = new Mat(gh, gw, CvType.CV_8UC1);
                byte[] gcBytes = new byte[gw * gh];

                float fCx = (info != null && info.humanDetected) ? info.centerX * gcScale : gw * 0.5f;
                float fW = (info != null && info.humanDetected) ? Math.max(16f, info.faceWidth * gcScale) : gw * 0.36f;
                float fTop = (info != null && info.humanDetected) ? info.crownY * gcScale : gh * 0.14f;
                float fChin = (info != null && info.humanDetected) ? info.chinY * gcScale : gh * 0.60f;
                float fCy = (fTop + fChin) * 0.50f;
                float fRx = Math.max(12f, fW * 0.36f);
                float fRy = Math.max(16f, (fChin - fTop) * 0.44f);

                for (int y = 0; y < gh; y++) {
                    int sy = Math.min(h - 1, Math.round(y / gcScale));
                    for (int x = 0; x < gw; x++) {
                        int sx = Math.min(w - 1, Math.round(x / gcScale));
                        float nx = (x - fCx) / fRx;
                        float ny = (y - fCy) / fRy;
                        boolean inFaceCore = (nx * nx + ny * ny) < 0.70f;
                        boolean inBodyCore = (y > fChin && Math.abs(x - fCx) < fW * 0.42f);
                        boolean outerMargin = (x < gw * 0.05f || x > gw * 0.95f || y < gh * 0.04f) && !inFaceCore && !inBodyCore;

                        if (inFaceCore) {
                            gcBytes[y * gw + x] = (byte) Imgproc.GC_FGD;
                        } else if (hasMlMask) {
                            float p = mlAlpha[sy * w + sx];
                            if (outerMargin && p < 0.45f) gcBytes[y * gw + x] = (byte) Imgproc.GC_BGD;
                            else if (p >= 0.85f) gcBytes[y * gw + x] = (byte) Imgproc.GC_FGD;
                            else if (p >= 0.52f || inBodyCore) gcBytes[y * gw + x] = (byte) Imgproc.GC_PR_FGD;
                            else if (p >= 0.20f) gcBytes[y * gw + x] = (byte) Imgproc.GC_PR_BGD;
                            else gcBytes[y * gw + x] = (byte) Imgproc.GC_BGD;
                        } else {
                            if (inBodyCore) gcBytes[y * gw + x] = (byte) Imgproc.GC_FGD;
                            else if (outerMargin) gcBytes[y * gw + x] = (byte) Imgproc.GC_BGD;
                            else if (Math.abs(x - fCx) < fW * 1.15f && y >= fTop * 0.85f) gcBytes[y * gw + x] = (byte) Imgproc.GC_PR_FGD;
                            else gcBytes[y * gw + x] = (byte) Imgproc.GC_PR_BGD;
                        }
                    }
                }
                gcMask.put(0, 0, gcBytes);

                Mat bgModel = new Mat();
                Mat fgModel = new Mat();
                Imgproc.grabCut(rgb, gcMask, new org.opencv.core.Rect(), bgModel, fgModel, 3, Imgproc.GC_INIT_WITH_MASK);
                gcMask.get(0, 0, gcBytes);

                // Upscale binary GrabCut result & merge cleanly with neural confidence
                float[] gcFloat = new float[gw * gh];
                for (int i = 0; i < gcBytes.length; i++) {
                    byte v = gcBytes[i];
                    gcFloat[i] = (v == Imgproc.GC_FGD || v == Imgproc.GC_PR_FGD) ? 1.0f : 0.0f;
                }
                Mat gcMat = new Mat(gh, gw, CvType.CV_32FC1);
                gcMat.put(0, 0, gcFloat);
                Mat gcUp = new Mat();
                Imgproc.resize(gcMat, gcUp, new Size(w, h), 0, 0, Imgproc.INTER_LINEAR);
                float[] gcFull = new float[w * h];
                gcUp.get(0, 0, gcFull);

                for (int i = 0; i < finalAlpha.length; i++) {
                    if (hasMlMask) {
                        // Crisp consensus: keep hair detail from ML Kit while removing stubborn background via GrabCut
                        float ml = mlAlpha[i];
                        float gc = gcFull[i];
                        finalAlpha[i] = (ml >= 0.72f) ? Math.max(ml, gc)
                                : (ml <= 0.30f && gc < 0.5f) ? 0f
                                : (ml * 0.55f + gc * 0.45f);
                    } else {
                        finalAlpha[i] = gcFull[i];
                    }
                }

                rgba.release(); rgb.release(); gcMask.release();
                bgModel.release(); fgModel.release(); gcMat.release(); gcUp.release();
            } catch (Exception ignored) {
                if (!hasMlMask) return preserveRgb ? null : replaceBackgroundFallbackCutout(src, info, 38);
            }
        } else if (!hasMlMask) {
            return preserveRgb ? null : replaceBackgroundFallbackCutout(src, info, 38);
        }

        // Reinforce face/neck core & apply smooth 5x5 Gaussian feathering on alpha matte
        if (info != null && info.humanDetected) {
            float fCx = info.centerX;
            float fRx = Math.max(24f, info.faceWidth * 0.36f);
            float fCy = (info.crownY + info.chinY) * 0.52f;
            float fRy = Math.max(30f, (info.chinY - info.crownY) * 0.44f);
            float neckTop = info.chinY - fRy * 0.12f;
            float chestHalf = Math.max(34f, info.faceWidth * 0.44f);
            for (int y = 0; y < h; y++) {
                for (int x = 0; x < w; x++) {
                    float nx = (x - fCx) / fRx;
                    float ny = (y - fCy) / fRy;
                    if (nx * nx + ny * ny < 0.72f || (y > neckTop && Math.abs(x - fCx) < chestHalf)) {
                        finalAlpha[y * w + x] = Math.max(finalAlpha[y * w + x], 0.96f);
                    }
                }
            }
        }

        if (ensureOpenCV()) {
            try {
                Mat matte = new Mat(h, w, CvType.CV_32FC1);
                matte.put(0, 0, finalAlpha);
                Imgproc.GaussianBlur(matte, matte, new Size(5, 5), 1.0);
                matte.get(0, 0, finalAlpha);
                matte.release();
            } catch (Exception ignored) {}
        }

        int[] pixels = new int[w * h];
        src.getPixels(pixels, 0, w, 0, 0, w, h);

        int c1 = pixels[Math.min(h - 1, 8) * w + Math.min(w - 1, 8)];
        int c2 = pixels[Math.min(h - 1, 8) * w + Math.max(0, w - 9)];
        int oldBgR = (Color.red(c1) + Color.red(c2)) / 2;
        int oldBgG = (Color.green(c1) + Color.green(c2)) / 2;
        int oldBgB = (Color.blue(c1) + Color.blue(c2)) / 2;

        for (int i = 0; i < pixels.length; i++) {
            float c = finalAlpha[i];
            if (c <= 0.36f) {
                pixels[i] = Color.TRANSPARENT;
            } else if (c >= 0.80f) {
                pixels[i] = Color.argb(255, Color.red(pixels[i]), Color.green(pixels[i]), Color.blue(pixels[i]));
            } else {
                float t = (c - 0.36f) / 0.44f;
                float alpha = t * t * (3f - 2f * t);
                int pCol = pixels[i];
                if (preserveRgb) {
                    pixels[i] = (Math.round(alpha * 255f) << 24) | (pCol & 0x00ffffff);
                    continue;
                }
                float spill = (1f - alpha) * 0.45f;
                float norm = Math.max(0.45f, 1f - spill);
                int fgR = Math.max(0, Math.min(255, Math.round((Color.red(pCol) - spill * oldBgR) / norm)));
                int fgG = Math.max(0, Math.min(255, Math.round((Color.green(pCol) - spill * oldBgG) / norm)));
                int fgB = Math.max(0, Math.min(255, Math.round((Color.blue(pCol) - spill * oldBgB) / norm)));
                pixels[i] = Color.argb(Math.round(alpha * 255f), fgR, fgG, fgB);
            }
        }

        Bitmap out = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888);
        out.setPixels(pixels, 0, w, 0, 0, w, h);
        return out;
    }

    public static Bitmap replaceBackgroundAI(Bitmap src, int targetColor) {
        return replaceBackgroundAI(src, null, targetColor);
    }

    public static Bitmap replaceBackgroundAI(Bitmap src, PortraitInfo info, int targetColor) {
        Bitmap cutout = extractForegroundCutoutAI(src, info);
        if (cutout == null) return src;
        Bitmap out = Bitmap.createBitmap(cutout.getWidth(), cutout.getHeight(), Bitmap.Config.ARGB_8888);
        Canvas c = new Canvas(out);
        c.drawColor(targetColor);
        c.drawBitmap(cutout, 0f, 0f, new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG));
        return out;
    }

    private static Bitmap replaceBackgroundFallbackCutout(Bitmap src, PortraitInfo info, int tolerance) {
        int w = src.getWidth(), h = src.getHeight();
        int[] pixels = new int[w * h];
        src.getPixels(pixels, 0, w, 0, 0, w, h);
        int bg = pixels[2 * w + 2];
        int bgR = Color.red(bg), bgG = Color.green(bg), bgB = Color.blue(bg);
        float tolSq = tolerance * tolerance * 3.2f;

        float pCx = info != null && info.humanDetected ? info.centerX : w * 0.5f;
        float pCy = info != null && info.humanDetected ? (info.crownY + info.chinY) * 0.52f : h * 0.44f;
        float pRx = info != null && info.humanDetected ? Math.max(24f, info.faceWidth * 0.44f) : w * 0.24f;
        float pRy = info != null && info.humanDetected ? Math.max(30f, (info.chinY - info.crownY) * 0.52f) : h * 0.30f;

        boolean[] visited = new boolean[w * h];
        ArrayDeque<Integer> q = new ArrayDeque<>();
        for (int x = 0; x < w; x += 2) { q.add(x); visited[x] = true; }
        for (int y = 0; y < h; y += 2) {
            int l = y * w, r = y * w + (w - 1);
            if (!visited[l]) { q.add(l); visited[l] = true; }
            if (!visited[r]) { q.add(r); visited[r] = true; }
        }

        while (!q.isEmpty()) {
            int idx = q.poll();
            int x = idx % w, y = idx / w;
            if (Math.hypot((x - pCx) / pRx, (y - pCy) / pRy) < 1.0) continue;
            if (info != null && y > info.chinY && Math.abs(x - pCx) < pRx * 1.1f) continue;
            int col = pixels[idx];
            int dr = Color.red(col) - bgR, dg = Color.green(col) - bgG, db = Color.blue(col) - bgB;
            if (dr * dr + dg * dg + db * db > tolSq) continue;
            pixels[idx] = Color.TRANSPARENT;
            for (int n : new int[]{idx - 1, idx + 1, idx - w, idx + w}) {
                if (n >= 0 && n < pixels.length && !visited[n]) { visited[n] = true; q.add(n); }
            }
        }
        Bitmap out = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888);
        out.setPixels(pixels, 0, w, 0, 0, w, h);
        return out;
    }

    /**
     * Strictly frames Head Crown + Face + Neck + Required Upper Chest for Passport size.
     */
    public static Bitmap renderPassportPhoto(
            Bitmap src,
            PortraitInfo info,
            int targetW,
            int targetH,
            float userZoom,
            float panX,
            float panY,
            int suitMode,
            int bgColor,
            boolean doReplaceBg
    ) {
        return renderPassportPhoto(src, null, info, targetW, targetH, userZoom, panX, panY, suitMode, bgColor, doReplaceBg);
    }

    public static Bitmap renderPassportPhoto(
            Bitmap src,
            Bitmap precomputedCutout,
            PortraitInfo info,
            int targetW,
            int targetH,
            float userZoom,
            float panX,
            float panY,
            int suitMode,
            int bgColor,
            boolean doReplaceBg
    ) {
        if (src == null) return null;

        if (doReplaceBg && precomputedCutout == null) {
            precomputedCutout = extractPassportCutout(src, info);
            if (precomputedCutout == null) doReplaceBg = false;
        }
        Bitmap working = doReplaceBg ? precomputedCutout : src;

        Bitmap out = Bitmap.createBitmap(targetW, targetH, Bitmap.Config.ARGB_8888);
        Canvas canvas = new Canvas(out);
        if (doReplaceBg) {
            canvas.drawColor(bgColor);
        } else {
            // Match corner wall tone gently if zoomed out or landscape canvas widens past source
            canvas.drawColor(working.getPixel(Math.min(working.getWidth() - 1, 4), Math.min(working.getHeight() - 1, 4)));
        }

        float headH = Math.max(40f, info.chinY - info.crownY);
        float headRatio = targetW > targetH ? 0.58f : 0.54f;
        float fitScale = (targetH * headRatio) / headH;
        float minCoverW = (float) targetW / working.getWidth();
        float baseScale = doReplaceBg ? Math.max(fitScale, minCoverW * 0.72f) : Math.max(fitScale, minCoverW);
        float finalScale = baseScale * userZoom;

        float offsetX = (targetW * 0.5f) - (info.centerX * finalScale) + panX;
        float offsetY = (targetH * (targetW > targetH ? 0.08f : 0.11f)) - (info.crownY * finalScale) + panY;

        canvas.save();
        canvas.translate(offsetX, offsetY);
        canvas.scale(finalScale, finalScale);
        canvas.drawBitmap(working, 0f, 0f, new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG));
        canvas.restore();

        if (suitMode > 0 && !doReplaceBg) {
            float renderedChinY = (info.chinY * finalScale) + offsetY;
            float neckY = Math.max(targetH * 0.58f, Math.min(targetH * 0.78f, renderedChinY + targetH * 0.045f));
            drawFormalSuit(canvas, targetW, targetH, neckY, suitMode);
        }

        return out;
    }

    private static void drawFormalSuit(Canvas c, int w, int h, float neckY, int suitMode) {
        int suitColor = suitMode == 2 ? Color.parseColor("#1E3A8A")
                : (suitMode == 3 ? Color.parseColor("#1F2937") : Color.parseColor("#111827"));
        int tieColor = suitMode == 2 ? Color.parseColor("#B91C1C") : Color.parseColor("#991B1B");

        Paint shirtPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
        shirtPaint.setColor(Color.WHITE);
        Paint suitPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
        suitPaint.setColor(suitColor);
        Paint lapelPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
        lapelPaint.setColor(Color.parseColor("#0B0F19"));
        lapelPaint.setStyle(Paint.Style.STROKE);
        lapelPaint.setStrokeWidth(Math.max(2f, w * 0.008f));

        float cx = w * 0.5f;
        float collarHalf = w * 0.16f;
        float shoulderW = w * 0.52f;
        float dropY = h * 1.05f;

        Path shirt = new Path();
        shirt.moveTo(cx - collarHalf * 0.9f, neckY);
        shirt.lineTo(cx + collarHalf * 0.9f, neckY);
        shirt.lineTo(cx + collarHalf * 1.3f, dropY);
        shirt.lineTo(cx - collarHalf * 1.3f, dropY);
        shirt.close();
        c.drawPath(shirt, shirtPaint);

        if (suitMode == 1 || suitMode == 2) {
            Paint tiePaint = new Paint(Paint.ANTI_ALIAS_FLAG);
            tiePaint.setColor(tieColor);
            Path tie = new Path();
            tie.moveTo(cx - w * 0.032f, neckY + h * 0.02f);
            tie.lineTo(cx + w * 0.032f, neckY + h * 0.02f);
            tie.lineTo(cx + w * 0.048f, dropY);
            tie.lineTo(cx - w * 0.048f, dropY);
            tie.close();
            c.drawPath(tie, tiePaint);
        }

        Path leftJacket = new Path();
        leftJacket.moveTo(cx - collarHalf, neckY - h * 0.01f);
        leftJacket.quadTo(cx - shoulderW * 0.72f, neckY + h * 0.04f, -w * 0.05f, h * 0.88f);
        leftJacket.lineTo(-w * 0.05f, dropY);
        leftJacket.lineTo(cx - (suitMode == 3 ? w * 0.08f : w * 0.02f), dropY);
        leftJacket.close();
        c.drawPath(leftJacket, suitPaint);

        Path rightJacket = new Path();
        rightJacket.moveTo(cx + collarHalf, neckY - h * 0.01f);
        rightJacket.quadTo(cx + shoulderW * 0.72f, neckY + h * 0.04f, w * 1.05f, h * 0.88f);
        rightJacket.lineTo(w * 1.05f, dropY);
        rightJacket.lineTo(cx + (suitMode == 3 ? w * 0.08f : w * 0.02f), dropY);
        rightJacket.close();
        c.drawPath(rightJacket, suitPaint);

        c.drawLine(cx - collarHalf, neckY, cx - w * 0.03f, h * 0.94f, lapelPaint);
        c.drawLine(cx + collarHalf, neckY, cx + w * 0.03f, h * 0.94f, lapelPaint);
    }

    /**
     * Real OpenCV C++ 4-Corner Document Edge Detection & Perspective Warp.
     */
    public static Bitmap autoPerspectiveCropDoc(Bitmap src) {
        return autoPerspectiveCropDocWithHint(src, null);
    }

    /**
     * Pro-grade auto crop that runs high-res multi-engine detection on the captured photo
     * AND cross-validates against an optional live-camera locked quad hint, picking whichever
     * aligns better with the true paper boundaries on the full-res photo.
     */
    public static Bitmap autoPerspectiveCropDocWithHint(Bitmap src, PointF[] liveHintQuad) {
        if (src == null || !ensureOpenCV()) return src;
        try {
            PointF[] best = detectBestDocumentQuad(src, liveHintQuad);
            if (best == null) return src;
            return perspectiveCropWithQuad(src, best);
        } catch (Exception e) {
            return src;
        }
    }

    public static String serializeQuad(PointF[] quad) {
        if (quad == null || quad.length != 4) return "";
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < 4; i++) {
            if (i > 0) sb.append(',');
            sb.append(String.format(java.util.Locale.US, "%.4f,%.4f", quad[i].x, quad[i].y));
        }
        return sb.toString();
    }

    public static PointF[] parseQuad(String encoded) {
        if (encoded == null || encoded.trim().isEmpty()) return null;
        try {
            String[] parts = encoded.trim().split(",");
            if (parts.length != 8) return null;
            PointF[] q = new PointF[4];
            for (int i = 0; i < 4; i++) {
                float x = Math.max(0.01f, Math.min(0.99f, Float.parseFloat(parts[i * 2])));
                float y = Math.max(0.01f, Math.min(0.99f, Float.parseFloat(parts[i * 2 + 1])));
                q[i] = new PointF(x, y);
            }
            return q;
        } catch (Exception e) {
            return null;
        }
    }

    private static Point[] orderQuadPoints(Point[] pts) {
        Point[] sorted = new Point[4];
        Arrays.sort(pts, Comparator.comparingDouble(p -> p.x + p.y));
        sorted[0] = pts[0]; // Top-Left
        sorted[2] = pts[3]; // Bottom-Right
        Arrays.sort(pts, Comparator.comparingDouble(p -> p.y - p.x));
        sorted[1] = pts[0]; // Top-Right
        sorted[3] = pts[3]; // Bottom-Left
        return sorted;
    }

    private static final class ScoredQuad {
        final PointF[] quad;
        final double score;
        ScoredQuad(PointF[] quad, double score) {
            this.quad = quad;
            this.score = score;
        }
    }

    private static double polygonArea(Point[] pts) {
        double a = 0;
        for (int i = 0; i < 4; i++) {
            Point p1 = pts[i];
            Point p2 = pts[(i + 1) % 4];
            a += (p1.x * p2.y - p2.x * p1.y);
        }
        return Math.abs(a) * 0.5;
    }

    private static double cornerAngleDeg(Point prev, Point cur, Point next) {
        double ax = prev.x - cur.x, ay = prev.y - cur.y;
        double bx = next.x - cur.x, by = next.y - cur.y;
        double la = Math.hypot(ax, ay), lb = Math.hypot(bx, by);
        if (la < 1e-3 || lb < 1e-3) return 0;
        double cos = Math.max(-1.0, Math.min(1.0, (ax * bx + ay * by) / (la * lb)));
        return Math.toDegrees(Math.acos(cos));
    }

    private static Point intersectLines(double x1, double y1, double x2, double y2,
                                        double x3, double y3, double x4, double y4) {
        double denom = (x1 - x2) * (y3 - y4) - (y1 - y2) * (x3 - x4);
        if (Math.abs(denom) < 1e-4) return null;
        double px = ((x1 * y2 - y1 * x2) * (x3 - x4) - (x1 - x2) * (x3 * y4 - y3 * x4)) / denom;
        double py = ((x1 * y2 - y1 * x2) * (y3 - y4) - (y1 - y2) * (x3 * y4 - y3 * x4)) / denom;
        return new Point(px, py);
    }

    /**
     * Scores a 4-corner candidate quad by:
     * 1) Multi-channel Sobel edge gradient support along all 4 sides (45%)
     * 2) Interior-vs-exterior paper boundary contrast across all 4 edges (20%)
     * 3) Rectangularity (contourArea / quadArea >= 0.70) (15%)
     * 4) Corner angle validity (all 4 angles within 52..128 degrees) (10%)
     * 5) Area, centering & standard paper/ID/book aspect prior (10%)
     */
    private static double evaluateQuadCandidate(Point[] pts, double contourArea,
                                                byte[] gradBytes, byte[] rgbBytes, int sw, int sh) {
        double totalArea = sw * (double) sh;
        double qArea = polygonArea(pts);
        if (qArea < totalArea * 0.06 || qArea > totalArea * 0.985) return -1;

        double rectangularity = contourArea > 0 ? Math.min(1.0, contourArea / Math.max(1.0, qArea)) : 0.90;
        if (rectangularity < 0.65) return -1;

        double topW = Math.hypot(pts[1].x - pts[0].x, pts[1].y - pts[0].y);
        double botW = Math.hypot(pts[2].x - pts[3].x, pts[2].y - pts[3].y);
        double leftH = Math.hypot(pts[3].x - pts[0].x, pts[3].y - pts[0].y);
        double rightH = Math.hypot(pts[2].x - pts[1].x, pts[2].y - pts[1].y);
        double avgW = (topW + botW) * 0.5;
        double avgH = (leftH + rightH) * 0.5;
        if (avgW < sw * 0.16 || avgH < sh * 0.16) return -1;
        double aspect = avgW / Math.max(1.0, avgH);
        if (aspect < 0.30 || aspect > 3.2) return -1;

        // Check all 4 interior angles (real perspective A4/ID/Book corners are ~42..138 deg)
        double anglePenalty = 0;
        for (int i = 0; i < 4; i++) {
            double ang = cornerAngleDeg(pts[(i + 3) % 4], pts[i], pts[(i + 1) % 4]);
            if (ang < 42 || ang > 138) return -1;
            anglePenalty += Math.abs(90.0 - ang) / 48.0;
        }
        double angleScore = Math.max(0.0, 1.0 - (anglePenalty / 4.0));

        // Quad centroid for inward/outward normal orientation
        double qcx = (pts[0].x + pts[1].x + pts[2].x + pts[3].x) * 0.25;
        double qcy = (pts[0].y + pts[1].y + pts[2].y + pts[3].y) * 0.25;

        // Sample gradient magnitude + inside/outside color step along all 4 sides
        double sideSupportSum = 0;
        double sideContrastSum = 0;
        int strongSides = 0;
        for (int side = 0; side < 4; side++) {
            Point p0 = pts[side];
            Point p1 = pts[(side + 1) % 4];
            double dxE = p1.x - p0.x;
            double dyE = p1.y - p0.y;
            double lenE = Math.max(1.0, Math.hypot(dxE, dyE));
            // Outward unit normal
            double nx = dyE / lenE;
            double ny = -dxE / lenE;
            double midX = (p0.x + p1.x) * 0.5;
            double midY = (p0.y + p1.y) * 0.5;
            if ((midX + nx - qcx) * (midX - qcx) + (midY + ny - qcy) * (midY - qcy) < 0) {
                nx = -nx;
                ny = -ny;
            }

            double sideGrad = 0;
            double sideDiff = 0;
            int samples = 22;
            int validContrastSamples = 0;
            for (int s = 1; s < samples; s++) {
                double t = (double) s / samples;
                int px = Math.max(1, Math.min(sw - 2, (int) Math.round(p0.x + dxE * t)));
                int py = Math.max(1, Math.min(sh - 2, (int) Math.round(p0.y + dyE * t)));
                int maxG = 0;
                for (int dy = -1; dy <= 1; dy++) {
                    int row = (py + dy) * sw;
                    for (int dx = -1; dx <= 1; dx++) {
                        int g = gradBytes[row + px + dx] & 0xFF;
                        if (g > maxG) maxG = g;
                    }
                }
                sideGrad += maxG;

                if (rgbBytes != null) {
                    int ix = Math.max(0, Math.min(sw - 1, (int) Math.round(px - nx * 4.0)));
                    int iy = Math.max(0, Math.min(sh - 1, (int) Math.round(py - ny * 4.0)));
                    int ox = Math.max(0, Math.min(sw - 1, (int) Math.round(px + nx * 4.0)));
                    int oy = Math.max(0, Math.min(sh - 1, (int) Math.round(py + ny * 4.0)));
                    int iOff = (iy * sw + ix) * 3;
                    int oOff = (oy * sw + ox) * 3;
                    int cDiff = Math.abs((rgbBytes[iOff] & 0xFF) - (rgbBytes[oOff] & 0xFF))
                            + Math.abs((rgbBytes[iOff + 1] & 0xFF) - (rgbBytes[oOff + 1] & 0xFF))
                            + Math.abs((rgbBytes[iOff + 2] & 0xFF) - (rgbBytes[oOff + 2] & 0xFF));
                    sideDiff += Math.min(180, cDiff);
                    validContrastSamples++;
                }
            }
            double avgSideGrad = sideGrad / (samples - 1);
            double avgSideContrast = validContrastSamples > 0 ? (sideDiff / validContrastSamples) : 0;
            if (avgSideGrad >= 22.0 || avgSideContrast >= 42.0) strongSides++;
            sideSupportSum += Math.min(1.0, avgSideGrad / 72.0);
            sideContrastSum += Math.min(1.0, avgSideContrast / 95.0);
        }
        if (strongSides < 2) return -1;
        double edgeScore = sideSupportSum / 4.0;
        double contrastScore = sideContrastSum / 4.0;

        // Centering + ideal area + paper/ID aspect bonus
        double cx = qcx / sw;
        double cy = qcy / sh;
        double centerDist = Math.hypot(cx - 0.5, cy - 0.5);
        double centerScore = Math.max(0.0, 1.0 - centerDist * 1.5);
        double areaFrac = qArea / totalArea;
        double areaScore = (areaFrac >= 0.20 && areaFrac <= 0.88) ? 1.0 : 0.72;
        boolean standardRatio = (aspect >= 0.60 && aspect <= 0.85) || (aspect >= 1.25 && aspect <= 1.75);
        double ratioBonus = standardRatio ? 1.0 : 0.82;

        return edgeScore * 0.45
                + contrastScore * 0.20
                + rectangularity * 0.15
                + angleScore * 0.10
                + (centerScore * 0.4 + areaScore * 0.4 + ratioBonus * 0.2) * 0.10;
    }

    private static void collectScoredQuads(List<MatOfPoint> contours, byte[] gradBytes, byte[] rgbBytes,
                                           int sw, int sh, List<ScoredQuad> outList) {
        double totalArea = sw * (double) sh;
        double minArea = totalArea * 0.12;
        double maxArea = totalArea * 0.95;

        contours.sort((a, b) -> Double.compare(Imgproc.contourArea(b), Imgproc.contourArea(a)));
        for (int i = 0; i < Math.min(5, contours.size()); i++) {
            MatOfPoint cnt = contours.get(i);
            double area = Imgproc.contourArea(cnt);
            if (area < minArea) break;
            if (area > maxArea) continue;

            org.opencv.core.MatOfInt hullIdx = new org.opencv.core.MatOfInt();
            Imgproc.convexHull(cnt, hullIdx);
            Point[] cntPts = cnt.toArray();
            int[] indices = hullIdx.toArray();
            Point[] hullPts = new Point[indices.length];
            for (int j = 0; j < indices.length; j++) hullPts[j] = cntPts[indices[j]];
            hullIdx.release();

            MatOfPoint2f hull2f = new MatOfPoint2f(hullPts);
            double peri = Imgproc.arcLength(hull2f, true);
            boolean addedPoly = false;
            for (double eps : new double[]{0.02, 0.035, 0.055}) {
                MatOfPoint2f approx = new MatOfPoint2f();
                Imgproc.approxPolyDP(hull2f, approx, eps * peri, true);
                if (approx.total() == 4) {
                    Point[] pts = orderQuadPoints(approx.toArray());
                    double sc = evaluateQuadCandidate(pts, area, gradBytes, rgbBytes, sw, sh);
                    if (sc > 0.34) {
                        outList.add(new ScoredQuad(normalizeQuad(pts, sw, sh), sc));
                        addedPoly = true;
                    }
                    approx.release();
                    if (addedPoly) break;
                } else {
                    approx.release();
                }
            }

            if (!addedPoly && area >= totalArea * 0.18) {
                org.opencv.core.RotatedRect rr = Imgproc.minAreaRect(hull2f);
                Point[] rectPts = new Point[4];
                rr.points(rectPts);
                Point[] ordered = orderQuadPoints(rectPts);
                double sc = evaluateQuadCandidate(ordered, area, gradBytes, rgbBytes, sw, sh);
                if (sc > 0.36) {
                    outList.add(new ScoredQuad(normalizeQuad(ordered, sw, sh), sc * 0.94));
                }
            }
            hull2f.release();
        }
    }

    /**
     * Engine 2: Probabilistic Hough Line-Intersection Quad Generator.
     * Reconstructs exact razor-sharp 4-corner quads even when a finger covers a corner
     * or a shadow breaks a contour edge.
     */
    private static void collectHoughLineQuads(Mat edges, byte[] gradBytes, byte[] rgbBytes,
                                              int sw, int sh, List<ScoredQuad> outList) {
        Mat lines = new Mat();
        double minLen = Math.min(sw, sh) * 0.18;
        Imgproc.HoughLinesP(edges, lines, 1.0, Math.PI / 180.0, 28, minLen, 16.0);
        if (lines.rows() < 4) {
            lines.release();
            return;
        }

        List<double[]> topLines = new ArrayList<>();
        List<double[]> botLines = new ArrayList<>();
        List<double[]> leftLines = new ArrayList<>();
        List<double[]> rightLines = new ArrayList<>();

        for (int i = 0; i < lines.rows(); i++) {
            double[] l = lines.get(i, 0);
            if (l == null || l.length < 4) continue;
            double x1 = l[0], y1 = l[1], x2 = l[2], y2 = l[3];
            double len = Math.hypot(x2 - x1, y2 - y1);
            double ang = Math.abs(Math.toDegrees(Math.atan2(y2 - y1, x2 - x1)));
            if (ang > 90) ang = 180 - ang;
            double mx = (x1 + x2) * 0.5;
            double my = (y1 + y2) * 0.5;
            double[] seg = new double[]{x1, y1, x2, y2, len};

            if (ang <= 34.0) {
                if (my < sh * 0.48) topLines.add(seg);
                else if (my > sh * 0.52) botLines.add(seg);
            } else if (ang >= 56.0) {
                if (mx < sw * 0.48) leftLines.add(seg);
                else if (mx > sw * 0.52) rightLines.add(seg);
            }
        }
        lines.release();

        if (topLines.isEmpty() || botLines.isEmpty() || leftLines.isEmpty() || rightLines.isEmpty()) {
            return;
        }

        // Keep top-3 longest segments per border side
        Comparator<double[]> byLenDesc = (a, b) -> Double.compare(b[4], a[4]);
        topLines.sort(byLenDesc);
        botLines.sort(byLenDesc);
        leftLines.sort(byLenDesc);
        rightLines.sort(byLenDesc);

        int maxT = Math.min(3, topLines.size());
        int maxB = Math.min(3, botLines.size());
        int maxL = Math.min(3, leftLines.size());
        int maxR = Math.min(3, rightLines.size());

        double padX = sw * 0.08;
        double padY = sh * 0.08;
        for (int ti = 0; ti < maxT; ti++) {
            double[] t = topLines.get(ti);
            for (int bi = 0; bi < maxB; bi++) {
                double[] b = botLines.get(bi);
                for (int li = 0; li < maxL; li++) {
                    double[] l = leftLines.get(li);
                    for (int ri = 0; ri < maxR; ri++) {
                        double[] r = rightLines.get(ri);
                        Point tl = intersectLines(t[0], t[1], t[2], t[3], l[0], l[1], l[2], l[3]);
                        Point tr = intersectLines(t[0], t[1], t[2], t[3], r[0], r[1], r[2], r[3]);
                        Point br = intersectLines(b[0], b[1], b[2], b[3], r[0], r[1], r[2], r[3]);
                        Point bl = intersectLines(b[0], b[1], b[2], b[3], l[0], l[1], l[2], l[3]);
                        if (tl == null || tr == null || br == null || bl == null) continue;

                        Point[] rawPts = new Point[]{tl, tr, br, bl};
                        boolean inBounds = true;
                        for (Point p : rawPts) {
                            if (p.x < -padX || p.x > sw + padX || p.y < -padY || p.y > sh + padY) {
                                inBounds = false;
                                break;
                            }
                            p.x = Math.max(1.0, Math.min(sw - 2.0, p.x));
                            p.y = Math.max(1.0, Math.min(sh - 2.0, p.y));
                        }
                        if (!inBounds) continue;

                        Point[] ordered = orderQuadPoints(rawPts);
                        double sc = evaluateQuadCandidate(ordered, -1, gradBytes, rgbBytes, sw, sh);
                        if (sc > 0.36) {
                            outList.add(new ScoredQuad(normalizeQuad(ordered, sw, sh), sc * 1.03));
                        }
                    }
                }
            }
        }
    }

    /**
     * Picks a clean paper seed inside the center 30% (brightest non-ink pixel) so floodFill never seeds on black printed text!
     */
    private static Point findCleanPaperSeed(Mat closedGray, int sw, int sh) {
        int x0 = (int) (sw * 0.35), x1 = (int) (sw * 0.65);
        int y0 = (int) (sh * 0.35), y1 = (int) (sh * 0.65);
        byte[] g = new byte[sw * sh];
        closedGray.get(0, 0, g);
        int bestX = sw / 2, bestY = sh / 2, bestLum = -1;
        for (int y = y0; y <= y1; y += 3) {
            for (int x = x0; x <= x1; x += 3) {
                int lum = g[y * sw + x] & 0xFF;
                if (lum > bestLum) {
                    bestLum = lum;
                    bestX = x;
                    bestY = y;
                }
            }
        }
        return new Point(bestX, bestY);
    }

    private static PointF[] normalizeQuad(Point[] pts, int sw, int sh) {
        PointF[] out = new PointF[4];
        for (int k = 0; k < 4; k++) {
            out[k] = new PointF(
                    Math.max(0.01f, Math.min(0.99f, (float) (pts[k].x / sw))),
                    Math.max(0.01f, Math.min(0.99f, (float) (pts[k].y / sh)))
            );
        }
        return out;
    }

    /**
     * Hybrid Neural AI + 4-Engine OpenCV Document Quad Detector (camlab Pro):
     * 1) Runs offline DocAligner LCNet-100 BiFPN ONNX neural corner detector first.
     * 2) Fuses / falls back seamlessly to Multi-Channel Canny, Hough 4-Line Intersection,
     *    Clean-Seed RGB FloodFill, and Otsu scored by Sobel gradient + inside/outside contrast.
     */
    public static PointF[] detectDocumentQuadLive(Bitmap frame) {
        return detectBestDocumentQuad(frame, null, false);
    }

    public static PointF[] detectBestDocumentQuad(Bitmap frame, PointF[] liveHintQuad) {
        return detectBestDocumentQuad(frame, liveHintQuad, true);
    }

    public static PointF[] detectBestDocumentQuad(Bitmap frame, PointF[] liveHintQuad, boolean highAccuracy) {
        if (frame == null) return liveHintQuad;

        // Stage 0 (Primary): Offline Quad-Brain Neural AI (FastViT-SA24 83MB + U2-Net 176MB + FastViT-T8 + PointAI)
        AiDocumentDetector.AiQuadResult aiRes = AiDocumentDetector.detectQuad(frame, highAccuracy);
        if (aiRes != null && aiRes.quad != null && aiRes.confidence >= 0.36f) {
            return refineQuadSubPixel(frame, aiRes.quad);
        }

        if (!ensureOpenCV()) {
            if (aiRes != null && aiRes.quad != null) return aiRes.quad;
            PointF[] fb = detectDocumentQuadJavaFallback(frame);
            return fb != null ? fb : liveHintQuad;
        }
        try {
            Mat rgba = new Mat();
            Utils.bitmapToMat(frame, rgba);
            int w = rgba.width(), h = rgba.height();
            double scale = Math.min(1.0, 300.0 / Math.max(w, h));
            int sw = Math.max(48, (int) Math.round(w * scale));
            int sh = Math.max(48, (int) Math.round(h * scale));

            Mat small = new Mat();
            Imgproc.resize(rgba, small, new Size(sw, sh));
            Mat rgb = new Mat();
            Imgproc.cvtColor(small, rgb, Imgproc.COLOR_RGBA2RGB);

            // Erase interior printed text/lines so paper is a solid uniform region
            Mat closeKernel = Imgproc.getStructuringElement(Imgproc.MORPH_RECT, new Size(11, 11));
            Mat closedRgb = new Mat();
            Imgproc.morphologyEx(rgb, closedRgb, Imgproc.MORPH_CLOSE, closeKernel);
            Imgproc.GaussianBlur(closedRgb, closedRgb, new Size(5, 5), 0);

            byte[] rgbBytes = new byte[sw * sh * 3];
            closedRgb.get(0, 0, rgbBytes);

            Mat closedGray = new Mat();
            Imgproc.cvtColor(closedRgb, closedGray, Imgproc.COLOR_RGB2GRAY);

            // Compute fused Gray + Saturation + R/G/B max Sobel gradient magnitude
            Mat hsv = new Mat();
            Imgproc.cvtColor(closedRgb, hsv, Imgproc.COLOR_RGB2HSV);
            List<Mat> hsvCh = new ArrayList<>();
            Core.split(hsv, hsvCh);

            List<Mat> rgbCh = new ArrayList<>();
            Core.split(closedRgb, rgbCh);

            Mat gradMax = Mat.zeros(sh, sw, CvType.CV_8UC1);
            Mat[] gradInputs = new Mat[]{closedGray, hsvCh.get(1), rgbCh.get(0), rgbCh.get(1), rgbCh.get(2)};
            for (Mat ch : gradInputs) {
                Mat gx = new Mat(), gy = new Mat(), absGx = new Mat(), absGy = new Mat(), gMag = new Mat();
                Imgproc.Sobel(ch, gx, CvType.CV_16S, 1, 0, 3);
                Imgproc.Sobel(ch, gy, CvType.CV_16S, 0, 1, 3);
                Core.convertScaleAbs(gx, absGx);
                Core.convertScaleAbs(gy, absGy);
                Core.addWeighted(absGx, 0.5, absGy, 0.5, 0, gMag);
                Core.max(gradMax, gMag, gradMax);
                gx.release(); gy.release(); absGx.release(); absGy.release(); gMag.release();
            }
            byte[] gradBytes = new byte[sw * sh];
            gradMax.get(0, 0, gradBytes);

            List<ScoredQuad> candidates = new ArrayList<>();

            // Candidate Source 1: Multi-channel Canny edges (Gray + Saturation + R/G/B)
            Mat edges = Mat.zeros(sh, sw, CvType.CV_8UC1);
            for (Mat ch : new Mat[]{closedGray, hsvCh.get(1), rgbCh.get(0), rgbCh.get(2)}) {
                Mat eTmp = new Mat();
                Imgproc.Canny(ch, eTmp, 24, 88);
                Core.bitwise_or(edges, eTmp, edges);
                eTmp.release();
            }

            // Candidate Source 2: Hough Line-Intersection Quad (reconstructs exact corners across shadows/fingers)
            collectHoughLineQuads(edges, gradBytes, rgbBytes, sw, sh, candidates);

            Mat bridgeKernel = Imgproc.getStructuringElement(Imgproc.MORPH_RECT, new Size(7, 7));
            Mat closedEdges = new Mat();
            Imgproc.morphologyEx(edges, closedEdges, Imgproc.MORPH_CLOSE, bridgeKernel);
            Mat dilKernel = Imgproc.getStructuringElement(Imgproc.MORPH_RECT, new Size(5, 5));
            Imgproc.dilate(closedEdges, closedEdges, dilKernel);
            List<MatOfPoint> edgeContours = new ArrayList<>();
            Imgproc.findContours(closedEdges, edgeContours, new Mat(), Imgproc.RETR_EXTERNAL, Imgproc.CHAIN_APPROX_SIMPLE);
            collectScoredQuads(edgeContours, gradBytes, rgbBytes, sw, sh, candidates);

            // Candidate Source 3: Clean-Paper-Seeded RGB FloodFill at tol=20 and tol=32
            Point paperSeed = findCleanPaperSeed(closedGray, sw, sh);
            for (int tol : new int[]{20, 32}) {
                Mat ffMask = Mat.zeros(sh + 2, sw + 2, CvType.CV_8UC1);
                Mat ffWork = closedRgb.clone();
                org.opencv.core.Rect compRect = new org.opencv.core.Rect();
                int flags = 4 | (255 << 8) | Imgproc.FLOODFILL_MASK_ONLY | Imgproc.FLOODFILL_FIXED_RANGE;
                Imgproc.floodFill(
                        ffWork,
                        ffMask,
                        paperSeed,
                        new org.opencv.core.Scalar(255, 255, 255),
                        compRect,
                        new org.opencv.core.Scalar(tol, tol, tol),
                        new org.opencv.core.Scalar(tol, tol, tol),
                        flags
                );
                Mat innerMask = ffMask.submat(1, sh + 1, 1, sw + 1);
                Imgproc.morphologyEx(innerMask, innerMask, Imgproc.MORPH_CLOSE, closeKernel);
                List<MatOfPoint> ffContours = new ArrayList<>();
                Imgproc.findContours(innerMask, ffContours, new Mat(), Imgproc.RETR_EXTERNAL, Imgproc.CHAIN_APPROX_SIMPLE);
                collectScoredQuads(ffContours, gradBytes, rgbBytes, sw, sh, candidates);
                ffWork.release();
                ffMask.release();
                innerMask.release();
            }

            // Candidate Source 4: Otsu Bright-Paper Threshold
            Mat thresh = new Mat();
            Imgproc.threshold(closedGray, thresh, 0, 255, Imgproc.THRESH_BINARY | Imgproc.THRESH_OTSU);
            Imgproc.morphologyEx(thresh, thresh, Imgproc.MORPH_CLOSE, closeKernel);
            List<MatOfPoint> paperContours = new ArrayList<>();
            Imgproc.findContours(thresh, paperContours, new Mat(), Imgproc.RETR_EXTERNAL, Imgproc.CHAIN_APPROX_SIMPLE);
            collectScoredQuads(paperContours, gradBytes, rgbBytes, sw, sh, candidates);

            // Moderate-confidence Neural AI quad fused with OpenCV edge score
            if (aiRes != null && aiRes.quad != null) {
                Point[] aiPts = new Point[4];
                for (int i = 0; i < 4; i++) {
                    aiPts[i] = new Point(aiRes.quad[i].x * sw, aiRes.quad[i].y * sh);
                }
                Point[] orderedAi = orderQuadPoints(aiPts);
                double aiCvSc = evaluateQuadCandidate(orderedAi, -1, gradBytes, rgbBytes, sw, sh);
                double fusedSc = Math.max(0.42, aiCvSc) + 0.34 * aiRes.confidence;
                candidates.add(new ScoredQuad(normalizeQuad(orderedAi, sw, sh), fusedSc));
            }

            // Optional Live-Camera Locked Quad Hint validation
            if (liveHintQuad != null && liveHintQuad.length == 4) {
                Point[] hintPts = new Point[4];
                for (int i = 0; i < 4; i++) {
                    hintPts[i] = new Point(liveHintQuad[i].x * sw, liveHintQuad[i].y * sh);
                }
                Point[] orderedHint = orderQuadPoints(hintPts);
                double hintSc = evaluateQuadCandidate(orderedHint, -1, gradBytes, rgbBytes, sw, sh);
                if (hintSc > 0.30) {
                    candidates.add(new ScoredQuad(normalizeQuad(orderedHint, sw, sh), hintSc * 1.04));
                }
            }

            // Release all temporary OpenCV Mats
            rgba.release(); small.release(); rgb.release(); closeKernel.release();
            closedRgb.release(); closedGray.release(); hsv.release();
            for (Mat m : hsvCh) m.release();
            for (Mat m : rgbCh) m.release();
            gradMax.release(); edges.release(); closedEdges.release();
            bridgeKernel.release(); dilKernel.release(); thresh.release();

            // Select the highest-scoring verified document quad
            ScoredQuad best = null;
            for (ScoredQuad sq : candidates) {
                if (best == null || sq.score > best.score) best = sq;
            }
            if (best != null) return best.quad;
            if (aiRes != null && aiRes.quad != null) return aiRes.quad;
            return liveHintQuad;
        } catch (Exception e) {
            if (aiRes != null && aiRes.quad != null) return aiRes.quad;
            PointF[] fb = detectDocumentQuadJavaFallback(frame);
            return fb != null ? fb : liveHintQuad;
        }
    }

    /**
     * Pure-Java color + brightness contrast A4 paper bounding detector (fallback when OpenCV misses low-contrast edges).
     */
    private static PointF[] detectDocumentQuadJavaFallback(Bitmap src) {
        try {
            int sw = 96;
            int sh = Math.max(48, Math.round(src.getHeight() * (96f / Math.max(1, src.getWidth()))));
            Bitmap small = Bitmap.createScaledBitmap(src, sw, sh, true);
            int[] px = new int[sw * sh];
            small.getPixels(px, 0, sw, 0, 0, sw, sh);

            // Sample outer 4 corners as background color
            int[] corners = new int[]{
                    px[2 * sw + 2], px[2 * sw + (sw - 3)],
                    px[(sh - 3) * sw + 2], px[(sh - 3) * sw + (sw - 3)]
            };
            int bgR = 0, bgG = 0, bgB = 0;
            for (int c : corners) {
                bgR += Color.red(c); bgG += Color.green(c); bgB += Color.blue(c);
            }
            bgR /= 4; bgG /= 4; bgB /= 4;

            int minX = sw, maxX = -1, minY = sh, maxY = -1, hits = 0;
            for (int y = 2; y < sh - 2; y++) {
                for (int x = 2; x < sw - 2; x++) {
                    int c = px[y * sw + x];
                    int r = Color.red(c), g = Color.green(c), b = Color.blue(c);
                    int diff = Math.abs(r - bgR) + Math.abs(g - bgG) + Math.abs(b - bgB);
                    int lum = (r * 299 + g * 587 + b * 114) / 1000;
                    int sat = Math.max(r, Math.max(g, b)) - Math.min(r, Math.min(g, b));
                    boolean isPaper = diff > 52 || (lum > 175 && sat < 35 && diff > 28);
                    if (isPaper) {
                        hits++;
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }
            small.recycle();
            float areaRatio = (float) hits / (sw * sh);
            if (areaRatio < 0.14f || areaRatio > 0.94f || maxX - minX < sw * 0.25f || maxY - minY < sh * 0.25f) {
                return null;
            }
            float l = Math.max(0.02f, (float) minX / sw);
            float t = Math.max(0.02f, (float) minY / sh);
            float r = Math.min(0.98f, (float) maxX / sw);
            float b = Math.min(0.98f, (float) maxY / sh);
            return new PointF[]{ new PointF(l, t), new PointF(r, t), new PointF(r, b), new PointF(l, b) };
        } catch (Exception e) {
            return null;
        }
    }

    /**
     * Warps a document Bitmap using user-adjusted normalized [0..1] 4-corner quad [TL, TR, BR, BL].
     */
    public static Bitmap perspectiveCropWithQuad(Bitmap src, PointF[] normQuad) {
        if (src == null || normQuad == null || normQuad.length != 4 || !ensureOpenCV()) return src;
        try {
            Mat rgba = new Mat();
            Utils.bitmapToMat(src, rgba);
            int w = rgba.width(), h = rgba.height();

            Point[] pts = new Point[4];
            for (int i = 0; i < 4; i++) {
                pts[i] = new Point(normQuad[i].x * w, normQuad[i].y * h);
            }
            double wTop = Math.hypot(pts[1].x - pts[0].x, pts[1].y - pts[0].y);
            double wBot = Math.hypot(pts[2].x - pts[3].x, pts[2].y - pts[3].y);
            double hLeft = Math.hypot(pts[3].x - pts[0].x, pts[3].y - pts[0].y);
            double hRight = Math.hypot(pts[2].x - pts[1].x, pts[2].y - pts[1].y);

            // Perspective foreshortening correction: when a page is tilted away from the camera,
            // the shorter parallel edge foreshortens the perpendicular axis; restore natural proportions.
            double maxW = Math.max(wTop, wBot);
            double maxH = Math.max(hLeft, hRight);
            double minW = Math.max(1.0, Math.min(wTop, wBot));
            double minH = Math.max(1.0, Math.min(hLeft, hRight));
            double widthSkew = Math.min(1.45, Math.sqrt(maxW / minW));
            double heightSkew = Math.min(1.45, Math.sqrt(maxH / minH));

            int targetW = Math.max(200, Math.min(2600, (int) Math.round(maxW * heightSkew)));
            int targetH = Math.max(200, Math.min(2600, (int) Math.round(maxH * widthSkew)));

            MatOfPoint2f srcMat = new MatOfPoint2f(pts);
            MatOfPoint2f dstMat = new MatOfPoint2f(
                    new Point(0, 0),
                    new Point(targetW - 1, 0),
                    new Point(targetW - 1, targetH - 1),
                    new Point(0, targetH - 1)
            );
            Mat perspective = Imgproc.getPerspectiveTransform(srcMat, dstMat);
            Mat warped = new Mat();
            Imgproc.warpPerspective(rgba, warped, perspective, new Size(targetW, targetH), Imgproc.INTER_CUBIC);

            Bitmap out = Bitmap.createBitmap(warped.cols(), warped.rows(), Bitmap.Config.ARGB_8888);
            Utils.matToBitmap(warped, out);
            rgba.release(); perspective.release(); warped.release(); srcMat.release(); dstMat.release();
            return out;
        } catch (Exception e) {
            return src;
        }
    }

    /**
     * Pro-grade Shadow & Uneven Lighting Removal via Downscaled Background Illumination Division:
     * Estimates smooth paper illumination surface (dilate + large Gaussian blur) and divides each RGB
     * channel so shadows disappear and paper becomes clean white while text & stamps stay sharp and vivid.
     */
    private static Mat removeDocumentShadowsRgb(Mat rgb, double strength) {
        int w = rgb.width(), h = rgb.height();
        double s = Math.min(1.0, 240.0 / Math.max(w, h));
        int sw = Math.max(32, (int) Math.round(w * s));
        int sh = Math.max(32, (int) Math.round(h * s));

        Mat small = new Mat();
        Imgproc.resize(rgb, small, new Size(sw, sh));
        Mat dilKernel = Imgproc.getStructuringElement(Imgproc.MORPH_ELLIPSE, new Size(13, 13));
        Mat bgSmall = new Mat();
        Imgproc.dilate(small, bgSmall, dilKernel);
        Imgproc.GaussianBlur(bgSmall, bgSmall, new Size(21, 21), 0);

        Mat bgFull = new Mat();
        Imgproc.resize(bgSmall, bgFull, new Size(w, h), 0, 0, Imgproc.INTER_LINEAR);

        Mat srcF = new Mat(), bgF = new Mat(), normF = new Mat();
        rgb.convertTo(srcF, CvType.CV_32FC3);
        bgFull.convertTo(bgF, CvType.CV_32FC3);
        Core.max(bgF, new org.opencv.core.Scalar(40.0, 40.0, 40.0), bgF);
        Core.divide(srcF, bgF, normF, 255.0);

        Mat normU8 = new Mat();
        normF.convertTo(normU8, CvType.CV_8UC3);

        Mat out;
        if (strength >= 0.99) {
            out = normU8;
        } else {
            out = new Mat();
            Core.addWeighted(normU8, strength, rgb, 1.0 - strength, 0, out);
            normU8.release();
        }

        small.release(); dilKernel.release(); bgSmall.release(); bgFull.release();
        srcF.release(); bgF.release(); normF.release();
        return out;
    }

    private static Bitmap whitenDocument(Bitmap src, boolean soft) {
        int w = src.getWidth(), h = src.getHeight();
        double factor = Math.min(1.0, 680.0 / Math.max(w, h));
        int sw = Math.max(1, (int) Math.round(w * factor));
        int sh = Math.max(1, (int) Math.round(h * factor));
        Bitmap sample = Bitmap.createScaledBitmap(src, sw, sh, true);
        int[] samples = new int[sw * sh];
        try {
            sample.getPixels(samples, 0, sw, 0, 0, sw, sh);
        } finally {
            if (sample != src) sample.recycle();
        }
        DocumentWhitening estimated = DocumentWhitening.estimate(samples, sw, sh);
        Bitmap output = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888);
        int[] scanLine = new int[w];
        for (int y = 0; y < h; y++) {
            src.getPixels(scanLine, 0, w, 0, y, w, 1);
            estimated.applyRow(scanLine, y, h, soft);
            output.setPixels(scanLine, 0, w, 0, y, w, 1);
        }
        return output;
    }

    static Bitmap enhanceIdCardColor(Bitmap src) {
        // Preserve the existing photo-oriented filter for ID cards.
        return applyDocFilter(src, 7);
    }

    /** 0=Original, 1=White Paper, 2/3=Adaptive B&W, 4=Gray, 5=Soft Lighten, 6=Auto. */
    public static Bitmap applyDocFilter(Bitmap src, int mode) {
        if (src == null || mode == 0) return src;
        // Paper cleanup must still run if a device cannot initialize the native OpenCV library.
        if (mode == 1 || mode == 5) return whitenDocument(src, mode == 5);
        if (!ensureOpenCV()) return src;

        try {
            Mat rgba = new Mat();
            Utils.bitmapToMat(src, rgba);
            Mat dst = new Mat();

            if (mode == 2) {
                Mat rgb = new Mat();
                Imgproc.cvtColor(rgba, rgb, Imgproc.COLOR_RGBA2RGB);
                Mat flat = removeDocumentShadowsRgb(rgb, 0.90);
                Mat gray = new Mat();
                Imgproc.cvtColor(flat, gray, Imgproc.COLOR_RGB2GRAY);
                Imgproc.adaptiveThreshold(gray, dst, 255, Imgproc.ADAPTIVE_THRESH_GAUSSIAN_C, Imgproc.THRESH_BINARY, 25, 13);
                Imgproc.cvtColor(dst, dst, Imgproc.COLOR_GRAY2RGBA);
                rgb.release(); flat.release(); gray.release();
            } else if (mode == 3) {
                // B&W 2: Shadow-normalized crisp high-contrast ink threshold
                Mat rgb = new Mat();
                Imgproc.cvtColor(rgba, rgb, Imgproc.COLOR_RGBA2RGB);
                Mat flat = removeDocumentShadowsRgb(rgb, 0.95);
                Mat gray = new Mat();
                Imgproc.cvtColor(flat, gray, Imgproc.COLOR_RGB2GRAY);
                Imgproc.adaptiveThreshold(gray, dst, 255, Imgproc.ADAPTIVE_THRESH_MEAN_C, Imgproc.THRESH_BINARY, 31, 16);
                Imgproc.cvtColor(dst, dst, Imgproc.COLOR_GRAY2RGBA);
                rgb.release(); flat.release(); gray.release();
            } else if (mode == 4) {
                // Grayscale with illumination flatten + local contrast
                Mat rgb = new Mat();
                Imgproc.cvtColor(rgba, rgb, Imgproc.COLOR_RGBA2RGB);
                Mat flat = removeDocumentShadowsRgb(rgb, 0.72);
                Mat gray = new Mat();
                Imgproc.cvtColor(flat, gray, Imgproc.COLOR_RGB2GRAY);
                Imgproc.createCLAHE(1.7, new Size(8, 8)).apply(gray, gray);
                Imgproc.cvtColor(gray, dst, Imgproc.COLOR_GRAY2RGBA);
                rgb.release(); flat.release(); gray.release();
            } else if (mode == 6) {
                // Auto Enhance: shadow normalization + balanced LAB clarity + crisp text sharpening
                Mat rgb = new Mat();
                Imgproc.cvtColor(rgba, rgb, Imgproc.COLOR_RGBA2RGB);
                Mat flat = removeDocumentShadowsRgb(rgb, 0.75);
                Mat lab = new Mat();
                Imgproc.cvtColor(flat, lab, Imgproc.COLOR_RGB2Lab);
                List<Mat> channels = new ArrayList<>();
                Core.split(lab, channels);
                Imgproc.createCLAHE(1.6, new Size(8, 8)).apply(channels.get(0), channels.get(0));
                Core.merge(channels, lab);
                Imgproc.cvtColor(lab, flat, Imgproc.COLOR_Lab2RGB);
                Mat blurred = new Mat();
                Imgproc.GaussianBlur(flat, blurred, new Size(0, 0), 1.4);
                Core.addWeighted(flat, 1.38, blurred, -0.38, 4, flat);
                Imgproc.cvtColor(flat, dst, Imgproc.COLOR_RGB2RGBA);
                for (Mat c : channels) c.release();
                rgb.release(); flat.release(); lab.release(); blurred.release();
            } else if (mode == 7) {
                Mat rgb = new Mat();
                Imgproc.cvtColor(rgba, rgb, Imgproc.COLOR_RGBA2RGB);
                Mat flat = removeDocumentShadowsRgb(rgb, 0.92);
                flat.convertTo(flat, CvType.CV_8UC3, 1.24, -18);
                Mat hsv = new Mat();
                Imgproc.cvtColor(flat, hsv, Imgproc.COLOR_RGB2HSV);
                List<Mat> channels = new ArrayList<>();
                Core.split(hsv, channels);
                channels.get(1).convertTo(channels.get(1), CvType.CV_8UC1, 1.22, 0);
                Core.merge(channels, hsv);
                Imgproc.cvtColor(hsv, flat, Imgproc.COLOR_HSV2RGB);
                Mat blurred = new Mat();
                Imgproc.GaussianBlur(flat, blurred, new Size(0, 0), 1.3);
                Core.addWeighted(flat, 1.42, blurred, -0.42, 6, flat);
                Imgproc.cvtColor(flat, dst, Imgproc.COLOR_RGB2RGBA);
                for (Mat c : channels) c.release();
                rgb.release(); flat.release(); hsv.release(); blurred.release();
            } else {
                rgba.release(); dst.release();
                return src;
            }

            Bitmap out = Bitmap.createBitmap(dst.cols(), dst.rows(), Bitmap.Config.ARGB_8888);
            Utils.matToBitmap(dst, out);
            rgba.release(); dst.release();
            return out;
        } catch (Exception e) {
            return src;
        }
    }

    /**
     * Adjusts brightness (-100..+100) and contrast (0.5..2.0) cleanly using ColorMatrix.
     */
    public static Bitmap adjustBrightnessContrast(Bitmap src, float brightness, float contrast) {
        if (src == null) return null;
        if (Math.abs(brightness) < 0.5f && Math.abs(contrast - 1.0f) < 0.01f) return src;
        Bitmap out = Bitmap.createBitmap(src.getWidth(), src.getHeight(), Bitmap.Config.ARGB_8888);
        Canvas c = new Canvas(out);
        Paint p = new Paint(Paint.ANTI_ALIAS_FLAG);
        float t = (1f - contrast) * 128f + brightness;
        android.graphics.ColorMatrix cm = new android.graphics.ColorMatrix(new float[]{
                contrast, 0, 0, 0, t,
                0, contrast, 0, 0, t,
                0, 0, contrast, 0, t,
                0, 0, 0, 1, 0
        });
        p.setColorFilter(new android.graphics.ColorMatrixColorFilter(cm));
        c.drawBitmap(src, 0, 0, p);
        return out;
    }

    /**
     * Offline Object Counter using OpenCV contour analysis (returns normalized [0..1] centroids).
     */
    public static List<PointF> countObjectsInBitmap(Bitmap src) {
        List<PointF> centroids = new ArrayList<>();
        if (src == null) return centroids;
        if (ensureOpenCV()) {
            try {
                Mat rgba = new Mat();
                Utils.bitmapToMat(src, rgba);
                int w = rgba.width(), h = rgba.height();
                double sc = Math.min(1.0, 500.0 / Math.max(w, h));
                int sw = Math.max(64, (int) Math.round(w * sc));
                int sh = Math.max(64, (int) Math.round(h * sc));
                Mat small = new Mat();
                Imgproc.resize(rgba, small, new Size(sw, sh));
                Mat gray = new Mat();
                Imgproc.cvtColor(small, gray, Imgproc.COLOR_RGBA2GRAY);
                Imgproc.GaussianBlur(gray, gray, new Size(7, 7), 0);
                Mat thresh = new Mat();
                Imgproc.adaptiveThreshold(gray, thresh, 255, Imgproc.ADAPTIVE_THRESH_GAUSSIAN_C, Imgproc.THRESH_BINARY_INV, 25, 8);
                Mat kernel = Imgproc.getStructuringElement(Imgproc.MORPH_ELLIPSE, new Size(5, 5));
                Imgproc.morphologyEx(thresh, thresh, Imgproc.MORPH_OPEN, kernel);
                Imgproc.morphologyEx(thresh, thresh, Imgproc.MORPH_CLOSE, kernel);

                List<MatOfPoint> contours = new ArrayList<>();
                Mat hierarchy = new Mat();
                Imgproc.findContours(thresh, contours, hierarchy, Imgproc.RETR_EXTERNAL, Imgproc.CHAIN_APPROX_SIMPLE);
                double minArea = (sw * (double) sh) * 0.0022;
                double maxArea = (sw * (double) sh) * 0.45;
                for (MatOfPoint cnt : contours) {
                    double area = Imgproc.contourArea(cnt);
                    if (area >= minArea && area <= maxArea) {
                        org.opencv.core.Rect br = Imgproc.boundingRect(cnt);
                        float nx = Math.max(0.02f, Math.min(0.98f, (br.x + br.width * 0.5f) / (float) sw));
                        float ny = Math.max(0.02f, Math.min(0.98f, (br.y + br.height * 0.5f) / (float) sh));
                        centroids.add(new PointF(nx, ny));
                    }
                    cnt.release();
                }
                rgba.release(); small.release(); gray.release(); thresh.release(); kernel.release(); hierarchy.release();
                return centroids;
            } catch (Exception ignored) {
                centroids.clear();
            }
        }

        // Pure-Java connected-component fallback when OpenCV is unavailable
        try {
            int sw = 120;
            int sh = Math.max(48, Math.round(src.getHeight() * (120f / Math.max(1, src.getWidth()))));
            Bitmap small = Bitmap.createScaledBitmap(src, sw, sh, true);
            int[] px = new int[sw * sh];
            small.getPixels(px, 0, sw, 0, 0, sw, sh);
            small.recycle();

            long lumSum = 0;
            int[] lum = new int[sw * sh];
            for (int i = 0; i < px.length; i++) {
                int c = px[i];
                lum[i] = (Color.red(c) * 299 + Color.green(c) * 587 + Color.blue(c) * 114) / 1000;
                lumSum += lum[i];
            }
            int meanLum = (int) (lumSum / Math.max(1, px.length));
            int threshVal = Math.max(40, meanLum - 22);

            boolean[] visited = new boolean[sw * sh];
            int minBlob = Math.max(6, (int) (sw * sh * 0.0025f));
            int maxBlob = (int) (sw * sh * 0.40f);
            ArrayDeque<Integer> q = new ArrayDeque<>();

            for (int i = 0; i < px.length; i++) {
                if (visited[i] || lum[i] >= threshVal) continue;
                visited[i] = true;
                q.clear();
                q.add(i);
                int count = 0;
                long sx = 0, sy = 0;
                while (!q.isEmpty()) {
                    int idx = q.poll();
                    int x = idx % sw, y = idx / sw;
                    count++;
                    sx += x;
                    sy += y;
                    int[] nb = new int[]{idx - 1, idx + 1, idx - sw, idx + sw};
                    for (int n : nb) {
                        if (n >= 0 && n < px.length && !visited[n] && lum[n] < threshVal) {
                            if (Math.abs((n % sw) - x) <= 1) {
                                visited[n] = true;
                                q.add(n);
                            }
                        }
                    }
                }
                if (count >= minBlob && count <= maxBlob) {
                    float nx = Math.max(0.02f, Math.min(0.98f, (sx / (float) count) / sw));
                    float ny = Math.max(0.02f, Math.min(0.98f, (sy / (float) count) / sh));
                    centroids.add(new PointF(nx, ny));
                }
            }
        } catch (Exception ignored) {}
        return centroids;
    }

    /**
     * Module 1: Erase Handwriting — removes blue/red/green ink pixels to pure white
     * while darkening crisp black printed text to restore clean blank exam/question papers.
     */
    public static Bitmap eraseHandwriting(Bitmap src) {
        if (src == null) return null;
        int w = src.getWidth(), h = src.getHeight();
        int[] px = new int[w * h];
        src.getPixels(px, 0, w, 0, 0, w, h);

        for (int i = 0; i < px.length; i++) {
            int c = px[i];
            int r = Color.red(c), g = Color.green(c), b = Color.blue(c);
            int maxC = Math.max(r, Math.max(g, b));
            int minC = Math.min(r, Math.min(g, b));
            int sat = maxC - minC;
            int hsvSat = maxC == 0 ? 0 : (sat * 255) / maxC;
            int lum = (r * 299 + g * 587 + b * 114) / 1000;

            boolean isColoredInk = sat > 45 || hsvSat > 68 || (b - r) > 22 || (r - b) > 24 || ((g - r) > 22 && (g - b) > 18);
            if (isColoredInk) {
                px[i] = Color.WHITE;
            } else if (lum < 130 && sat < 35) {
                // Darken printed black text cleanly
                int nr = Math.max(0, (int) (r * 0.52f));
                int ng = Math.max(0, (int) (g * 0.52f));
                int nb = Math.max(0, (int) (b * 0.52f));
                px[i] = Color.rgb(nr, ng, nb);
            } else if (lum > 175) {
                px[i] = Color.WHITE;
            } else if (sat < 38) {
                // Smooth anti-aliased print edges
                int lift = Math.min(255, Math.round(lum * 1.15f));
                px[i] = Color.rgb(lift, lift, lift);
            } else {
                px[i] = Color.WHITE;
            }
        }

        Bitmap out = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888);
        out.setPixels(px, 0, w, 0, 0, w, h);
        return out;
    }

    /**
     * Module 2a: De-Moiré — suppresses rainbow color banding and screen scanlines
     * using OpenCV YCrCb chroma smoothing + edge-preserving bilateral luminance filter.
     */
    public static Bitmap removeMoire(Bitmap src) {
        if (src == null) return null;
        if (ensureOpenCV()) {
            try {
                Mat rgba = new Mat();
                Utils.bitmapToMat(src, rgba);
                Mat rgb = new Mat();
                Imgproc.cvtColor(rgba, rgb, Imgproc.COLOR_RGBA2RGB);

                Mat ycrcb = new Mat();
                Imgproc.cvtColor(rgb, ycrcb, Imgproc.COLOR_RGB2YCrCb);
                List<Mat> ch = new ArrayList<>();
                Core.split(ycrcb, ch);

                // Edge-preserving bilateral filter on luminance removes screen grid lines while keeping text sharp
                Mat yFiltered = new Mat();
                Imgproc.bilateralFilter(ch.get(0), yFiltered, 7, 45, 45);
                Mat yBlur = new Mat();
                Imgproc.GaussianBlur(yFiltered, yBlur, new Size(0, 0), 1.4);
                Mat ySharp = new Mat();
                Core.addWeighted(yFiltered, 1.22, yBlur, -0.22, 4, ySharp);

                // Heavy chroma smoothing eliminates rainbow moire bands completely
                Mat crSmooth = new Mat();
                Mat cbSmooth = new Mat();
                Imgproc.medianBlur(ch.get(1), crSmooth, 7);
                Imgproc.GaussianBlur(crSmooth, crSmooth, new Size(9, 9), 0);
                Imgproc.medianBlur(ch.get(2), cbSmooth, 7);
                Imgproc.GaussianBlur(cbSmooth, cbSmooth, new Size(9, 9), 0);

                List<Mat> mergedCh = Arrays.asList(ySharp, crSmooth, cbSmooth);
                Mat outYcrcb = new Mat();
                Core.merge(mergedCh, outYcrcb);
                Mat outRgb = new Mat();
                Imgproc.cvtColor(outYcrcb, outRgb, Imgproc.COLOR_YCrCb2RGB);
                Mat outRgba = new Mat();
                Imgproc.cvtColor(outRgb, outRgba, Imgproc.COLOR_RGB2RGBA);

                Bitmap out = Bitmap.createBitmap(outRgba.cols(), outRgba.rows(), Bitmap.Config.ARGB_8888);
                Utils.matToBitmap(outRgba, out);

                rgba.release(); rgb.release(); ycrcb.release();
                for (Mat m : ch) m.release();
                yFiltered.release(); yBlur.release(); ySharp.release();
                crSmooth.release(); cbSmooth.release(); outYcrcb.release();
                outRgb.release(); outRgba.release();
                return out;
            } catch (Exception ignored) {}
        }
        return adjustBrightnessContrast(src, 4f, 1.08f);
    }

    /**
     * Module 2b: HD Restore Sharpen — LAB local contrast enhancement + OpenCV Gaussian Unsharp Mask
     * Core.addWeighted(rgb, 1.65, blurred, -0.65, 0) to restore crisp HD text & details.
     */
    public static Bitmap hdRestoreSharpen(Bitmap src) {
        if (src == null) return null;
        if (ensureOpenCV()) {
            try {
                Mat rgba = new Mat();
                Utils.bitmapToMat(src, rgba);
                Mat rgb = new Mat();
                Imgproc.cvtColor(rgba, rgb, Imgproc.COLOR_RGBA2RGB);

                // Local contrast lift on L channel
                Mat lab = new Mat();
                Imgproc.cvtColor(rgb, lab, Imgproc.COLOR_RGB2Lab);
                List<Mat> ch = new ArrayList<>();
                Core.split(lab, ch);
                Imgproc.createCLAHE(1.6, new Size(8, 8)).apply(ch.get(0), ch.get(0));
                Core.merge(ch, lab);
                Imgproc.cvtColor(lab, rgb, Imgproc.COLOR_Lab2RGB);

                // Strong HD unsharp mask
                Mat blurred = new Mat();
                Imgproc.GaussianBlur(rgb, blurred, new Size(0, 0), 2.0);
                Mat sharpened = new Mat();
                Core.addWeighted(rgb, 1.65, blurred, -0.65, 0, sharpened);

                Mat outRgba = new Mat();
                Imgproc.cvtColor(sharpened, outRgba, Imgproc.COLOR_RGB2RGBA);

                Bitmap out = Bitmap.createBitmap(outRgba.cols(), outRgba.rows(), Bitmap.Config.ARGB_8888);
                Utils.matToBitmap(outRgba, out);

                rgba.release(); rgb.release(); lab.release();
                for (Mat m : ch) m.release();
                blurred.release(); sharpened.release(); outRgba.release();
                return out;
            } catch (Exception ignored) {}
        }
        return adjustBrightnessContrast(src, 0f, 1.22f);
    }

    /**
     * Book 2-Page Split: Splits a two-page book spread down the center spine into Left and Right pages.
     */
    public static Bitmap[] splitBookPages(Bitmap src) {
        if (src == null) return new Bitmap[0];
        int w = src.getWidth();
        int h = src.getHeight();
        if (w >= h) {
            int halfW = Math.max(1, w / 2);
            Bitmap left = Bitmap.createBitmap(src, 0, 0, halfW, h);
            Bitmap right = Bitmap.createBitmap(src, halfW, 0, Math.max(1, w - halfW), h);
            return new Bitmap[]{left, right};
        } else {
            int halfH = Math.max(1, h / 2);
            Bitmap top = Bitmap.createBitmap(src, 0, 0, w, halfH);
            Bitmap bottom = Bitmap.createBitmap(src, 0, halfH, w, Math.max(1, h - halfH));
            return new Bitmap[]{top, bottom};
        }
    }

    /**
     * Smart Eraser: Removes gray paper smudges, stains, and shadows to crisp white paper while preserving ink.
     */
    public static Bitmap smartEraseClean(Bitmap src) {
        if (src == null) return null;
        int w = src.getWidth(), h = src.getHeight();
        int[] px = new int[w * h];
        src.getPixels(px, 0, w, 0, 0, w, h);
        for (int i = 0; i < px.length; i++) {
            int c = px[i];
            int r = Color.red(c), g = Color.green(c), b = Color.blue(c);
            int lum = (r * 299 + g * 587 + b * 114) / 1000;
            int sat = Math.max(r, Math.max(g, b)) - Math.min(r, Math.min(g, b));
            if (lum > 182 && sat < 42) {
                px[i] = Color.WHITE;
            } else if (lum < 88) {
                px[i] = Color.rgb((int) (r * 0.65f), (int) (g * 0.65f), (int) (b * 0.65f));
            }
        }
        Bitmap out = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888);
        out.setPixels(px, 0, w, 0, 0, w, h);
        return out;
    }

    /**
     * Draws an Official Circular Verification Stamp (APPROVED, VERIFIED, CONFIDENTIAL, PAID).
     */
    public static Bitmap drawOfficialStamp(Bitmap src, String stampLabel) {
        if (src == null) return null;
        Bitmap out = src.copy(Bitmap.Config.ARGB_8888, true);
        Canvas c = new Canvas(out);
        int w = out.getWidth(), h = out.getHeight();
        float radius = Math.max(55f, Math.min(w, h) * 0.13f);
        float cx = w - radius * 1.45f;
        float cy = h - radius * 1.45f;

        int stampColor = Color.parseColor("#DC2626");
        if ("VERIFIED".equalsIgnoreCase(stampLabel)) stampColor = Color.parseColor("#00896C");
        else if ("PAID".equalsIgnoreCase(stampLabel)) stampColor = Color.parseColor("#1D4ED8");

        c.save();
        c.rotate(-14f, cx, cy);

        Paint ringPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
        ringPaint.setColor(stampColor);
        ringPaint.setStyle(Paint.Style.STROKE);
        ringPaint.setStrokeWidth(Math.max(3f, radius * 0.08f));
        c.drawCircle(cx, cy, radius, ringPaint);

        ringPaint.setStrokeWidth(Math.max(1.5f, radius * 0.03f));
        c.drawCircle(cx, cy, radius * 0.86f, ringPaint);

        Paint textPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
        textPaint.setColor(stampColor);
        textPaint.setTextAlign(Paint.Align.CENTER);
        textPaint.setFakeBoldText(true);
        textPaint.setTextSize(radius * 0.28f);
        c.drawText(stampLabel.toUpperCase(), cx, cy + radius * 0.08f, textPaint);

        textPaint.setTextSize(radius * 0.16f);
        c.drawText("★ camlab ★", cx, cy - radius * 0.36f, textPaint);
        String dateStr = new java.text.SimpleDateFormat("dd/MM/yyyy", java.util.Locale.US).format(new java.util.Date());
        c.drawText(dateStr, cx, cy + radius * 0.44f, textPaint);

        c.restore();
        return out;
    }

    /**
     * Generates a real, 100% scannable ISO/IEC 18004 QR Code Bitmap offline using ZXing.
     */
    public static Bitmap generateQrBitmap(String text, int sizePx) {
        if (text == null || text.trim().isEmpty()) text = "https://camlab.app";
        try {
            com.google.zxing.qrcode.QRCodeWriter writer = new com.google.zxing.qrcode.QRCodeWriter();
            java.util.Map<com.google.zxing.EncodeHintType, Object> hints = new java.util.EnumMap<>(com.google.zxing.EncodeHintType.class);
            hints.put(com.google.zxing.EncodeHintType.CHARACTER_SET, "UTF-8");
            hints.put(com.google.zxing.EncodeHintType.MARGIN, 2);
            com.google.zxing.common.BitMatrix matrix = writer.encode(text, com.google.zxing.BarcodeFormat.QR_CODE, sizePx, sizePx, hints);
            Bitmap bmp = Bitmap.createBitmap(sizePx, sizePx, Bitmap.Config.ARGB_8888);
            for (int y = 0; y < sizePx; y++) {
                for (int x = 0; x < sizePx; x++) {
                    bmp.setPixel(x, y, matrix.get(x, y) ? Color.parseColor("#0F172A") : Color.WHITE);
                }
            }
            return bmp;
        } catch (Exception e) {
            Bitmap fallback = Bitmap.createBitmap(sizePx, sizePx, Bitmap.Config.ARGB_8888);
            fallback.eraseColor(Color.WHITE);
            return fallback;
        }
    }

    /**
     * Offline QR Code & Barcode Decoder using Google ML Kit + ZXing fallback.
     */
    public static String decodeQrFromBitmap(Bitmap src) {
        if (src == null) return "";
        try {
            com.google.mlkit.vision.barcode.BarcodeScanner scanner =
                    com.google.mlkit.vision.barcode.BarcodeScanning.getClient();
            List<com.google.mlkit.vision.barcode.common.Barcode> codes =
                    Tasks.await(scanner.process(InputImage.fromBitmap(src, 0)));
            scanner.close();
            if (codes != null && !codes.isEmpty()) {
                StringBuilder sb = new StringBuilder();
                for (com.google.mlkit.vision.barcode.common.Barcode b : codes) {
                    if (b.getRawValue() != null) {
                        if (sb.length() > 0) sb.append("\n");
                        sb.append(b.getRawValue());
                    }
                }
                if (sb.length() > 0) return sb.toString();
            }
        } catch (Exception ignored) {}

        // ZXing fallback
        try {
            int w = src.getWidth(), h = src.getHeight();
            int[] px = new int[w * h];
            src.getPixels(px, 0, w, 0, 0, w, h);
            com.google.zxing.RGBLuminanceSource source = new com.google.zxing.RGBLuminanceSource(w, h, px);
            com.google.zxing.BinaryBitmap bmap = new com.google.zxing.BinaryBitmap(new com.google.zxing.common.HybridBinarizer(source));
            com.google.zxing.Result res = new com.google.zxing.MultiFormatReader().decode(bmap);
            return res != null && res.getText() != null ? res.getText() : "";
        } catch (Exception ignored) {
            return "";
        }
    }

    /**
     * Composes 2 or 4 pages onto a single A4 Collage Sheet (1240x1754 px).
     */
    public static Bitmap composeCollageSheet(List<Bitmap> pages) {
        if (pages == null || pages.isEmpty()) return null;
        int w = 1240, h = 1754;
        Bitmap out = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888);
        Canvas c = new Canvas(out);
        c.drawColor(Color.WHITE);

        int count = Math.min(4, pages.size());
        int cols = count <= 2 ? 1 : 2;
        int rows = count == 1 ? 1 : 2;
        float pad = 40f;
        float cellW = (w - pad * (cols + 1)) / cols;
        float cellH = (h - pad * (rows + 1)) / rows;

        Paint border = new Paint();
        border.setColor(Color.parseColor("#CBD5E1"));
        border.setStyle(Paint.Style.STROKE);
        border.setStrokeWidth(2f);
        Paint imgPaint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);

        for (int i = 0; i < count; i++) {
            Bitmap b = pages.get(i);
            int col = i % cols;
            int row = i / cols;
            float rx = pad + col * (cellW + pad);
            float ry = pad + row * (cellH + pad);
            float sc = Math.min(cellW / b.getWidth(), cellH / b.getHeight());
            float dw = b.getWidth() * sc, dh = b.getHeight() * sc;
            float dx = rx + (cellW - dw) * 0.5f;
            float dy = ry + (cellH - dh) * 0.5f;
            c.drawBitmap(b, null, new RectF(dx, dy, dx + dw, dy + dh), imgPaint);
            c.drawRect(rx, ry, rx + cellW, ry + cellH, border);
        }
        return out;
    }

    /**
     * Offline Bengali + English Neural OCR (Tesseract 4.x LSTM ben+eng) with ML Kit Latin fallback.
     */
    public static String extractTextOCR(Bitmap src) {
        return extractTextOCR(AiDocumentDetector.getAppContext(), src);
    }

    /** Use explicit context when OCR starts independently of the document detector. */
    public static String extractTextOCR(Context ctx, Bitmap src) {
        if (src == null) return "";
        try {
            if (ctx != null) {
                String tessText = BengaliOcrEngine.recognize(ctx.getApplicationContext(), src);
                if (tessText != null && !tessText.trim().isEmpty()) {
                    return tessText.trim();
                }
            }
        } catch (Throwable ignored) {}
        try {
            TextRecognizer recognizer = TextRecognition.getClient(TextRecognizerOptions.DEFAULT_OPTIONS);
            try {
                Text result = Tasks.await(recognizer.process(InputImage.fromBitmap(src, 0)));
                return result != null ? result.getText() : "";
            } finally {
                recognizer.close();
            }
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
            return "";
        } catch (Exception e) {
            return "";
        }
    }

    /**
     * Compose 200 DPI Print Sheet with exact Custom Sheet dimensions (mm), Photo dimensions (mm),
     * configurable Photos-Per-Row & Row Count.
     */
    public static Bitmap composePrintSheet(
            Bitmap singlePhoto,
            float photoMmW,
            float photoMmH,
            boolean isA4,
            int photosPerRow,
            int rowsWanted,
            boolean cutLines
    ) {
        return composePrintSheet(singlePhoto, photoMmW, photoMmH, isA4 ? 210f : 152.4f, isA4 ? 297f : 101.6f, photosPerRow, rowsWanted, cutLines);
    }

    public static Bitmap composePrintSheet(
            Bitmap singlePhoto,
            float photoMmW,
            float photoMmH,
            float sheetMmW,
            float sheetMmH,
            int photosPerRow,
            int rowsWanted,
            boolean cutLines
    ) {
        return composePrintSheet(singlePhoto, photoMmW, photoMmH, sheetMmW, sheetMmH, photosPerRow, rowsWanted, cutLines, false);
    }

    public static Bitmap composePrintSheet(
            Bitmap singlePhoto,
            float photoMmW,
            float photoMmH,
            float sheetMmW,
            float sheetMmH,
            int photosPerRow,
            int rowsWanted,
            boolean cutLines,
            boolean tileLandscapeOnSheet
    ) {
        if (singlePhoto == null) return null;
        int dpi = 200;
        sheetMmW = Math.max(40f, sheetMmW);
        sheetMmH = Math.max(40f, sheetMmH);

        Bitmap tileBmp = tileLandscapeOnSheet ? rotateBitmap(singlePhoto, 90f) : singlePhoto;
        float effPhotoMmW = tileLandscapeOnSheet ? photoMmH : photoMmW;
        float effPhotoMmH = tileLandscapeOnSheet ? photoMmW : photoMmH;

        int sheetW = Math.round((sheetMmW / 25.4f) * dpi);
        int sheetH = Math.round((sheetMmH / 25.4f) * dpi);

        Bitmap sheet = Bitmap.createBitmap(sheetW, sheetH, Bitmap.Config.ARGB_8888);
        Canvas c = new Canvas(sheet);
        c.drawColor(Color.WHITE);

        float photoW = (effPhotoMmW / 25.4f) * dpi;
        float photoH = (effPhotoMmH / 25.4f) * dpi;
        float gap = (3.5f / 25.4f) * dpi;
        float margin = (6f / 25.4f) * dpi;

        int cols = Math.max(1, photosPerRow);
        float usableW = sheetW - margin * 2f;
        float reqW = cols * photoW + (cols - 1) * gap;
        if (reqW > usableW) {
            float shrink = usableW / reqW;
            photoW *= shrink;
            photoH *= shrink;
            gap = Math.max(6f, gap * shrink);
        }

        int maxRowsFit = Math.max(1, (int) Math.floor((sheetH - margin * 2f + gap) / (photoH + gap)));
        int rows = (rowsWanted <= 0) ? maxRowsFit : Math.min(maxRowsFit, rowsWanted);

        float gridW = cols * photoW + (cols - 1) * gap;
        float startX = (sheetW - gridW) * 0.5f;
        float startY = margin + dpi * 0.08f;

        Paint borderPaint = new Paint();
        borderPaint.setColor(Color.parseColor("#CBD5E1"));
        borderPaint.setStyle(Paint.Style.STROKE);
        borderPaint.setStrokeWidth(1.5f);

        Paint cutPaint = new Paint();
        cutPaint.setColor(Color.parseColor("#94A3B8"));
        cutPaint.setStyle(Paint.Style.STROKE);
        cutPaint.setStrokeWidth(1.2f);
        cutPaint.setPathEffect(new DashPathEffect(new float[]{6f, 6f}, 0f));

        Paint imgPaint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);

        int count = 0;
        for (int r = 0; r < rows; r++) {
            float py = startY + r * (photoH + gap);
            if (py + photoH > sheetH - margin) break;
            for (int col = 0; col < cols; col++) {
                float px = startX + col * (photoW + gap);
                RectF dst = new RectF(px, py, px + photoW, py + photoH);
                c.drawBitmap(tileBmp, null, dst, imgPaint);
                c.drawRect(dst, borderPaint);

                if (cutLines) {
                    float mLen = Math.min(16f, gap * 0.5f);
                    c.drawLine(px - mLen, py, px, py, cutPaint);
                    c.drawLine(px, py - mLen, px, py, cutPaint);
                    c.drawLine(px + photoW, py, px + photoW + mLen, py, cutPaint);
                    c.drawLine(px + photoW, py - mLen, px + photoW, py, cutPaint);
                }
                count++;
            }
        }

        Paint footerPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
        footerPaint.setColor(Color.parseColor("#64748B"));
        footerPaint.setTextSize(dpi * 0.048f);
        c.drawText("camlab Print Studio | " + cols + " Photos/Row • " + count + " Total", margin, sheetH - dpi * 0.14f, footerPaint);
        return sheet;
    }

    /**
     * Offline Smart Watermark Remover: strips faint diagonal gray/colored watermarks
     * (bright/semi-transparent overlays) to crisp white while preserving dark printed text.
     */
    public static Bitmap removeWatermark(Bitmap src) {
        if (src == null) return null;
        Bitmap base = src.copy(Bitmap.Config.ARGB_8888, true);
        if (ensureOpenCV()) {
            try {
                Mat rgba = new Mat();
                Utils.bitmapToMat(base, rgba);
                Mat rgb = new Mat();
                Imgproc.cvtColor(rgba, rgb, Imgproc.COLOR_RGBA2RGB);
                Mat flat = removeDocumentShadowsRgb(rgb, 0.90);
                Mat outRgba = new Mat();
                Imgproc.cvtColor(flat, outRgba, Imgproc.COLOR_RGB2RGBA);
                Utils.matToBitmap(outRgba, base);
                rgba.release(); rgb.release(); flat.release(); outRgba.release();
            } catch (Exception ignored) {}
        }
        int w = base.getWidth(), h = base.getHeight();
        int[] px = new int[w * h];
        base.getPixels(px, 0, w, 0, 0, w, h);
        for (int i = 0; i < px.length; i++) {
            int c = px[i];
            int r = Color.red(c), g = Color.green(c), b = Color.blue(c);
            int lum = (r * 299 + g * 587 + b * 114) / 1000;
            int mx = Math.max(r, Math.max(g, b));
            int mn = Math.min(r, Math.min(g, b));
            int chroma = mx - mn;
            // Light gray watermark OR pale colored diagonal watermark -> clean white paper
            if (lum > 152 || (lum > 120 && chroma > 28)) {
                px[i] = Color.WHITE;
            } else if (lum < 115 && chroma < 35) {
                // Darken crisp black text slightly
                int d = Math.max(0, (int) (lum * 0.72));
                px[i] = Color.rgb(d, d, d);
            }
        }
        base.setPixels(px, 0, w, 0, 0, w, h);
        return base;
    }

    /**
     * Offline Faded Photo & Old Document Restorer: denoise + CLAHE contrast + saturation lift + sharpen.
     */
    public static Bitmap restoreOldPhoto(Bitmap src) {
        if (src == null) return null;
        if (!ensureOpenCV()) return adjustBrightnessContrast(src, 8f, 1.22f);
        try {
            Mat rgba = new Mat();
            Utils.bitmapToMat(src, rgba);
            Mat rgb = new Mat();
            Imgproc.cvtColor(rgba, rgb, Imgproc.COLOR_RGBA2RGB);
            Mat smooth = new Mat();
            Imgproc.bilateralFilter(rgb, smooth, 7, 45, 45);
            Mat lab = new Mat();
            Imgproc.cvtColor(smooth, lab, Imgproc.COLOR_RGB2Lab);
            List<Mat> ch = new ArrayList<>();
            Core.split(lab, ch);
            Imgproc.createCLAHE(2.2, new Size(8, 8)).apply(ch.get(0), ch.get(0));
            Core.merge(ch, lab);
            Mat restored = new Mat();
            Imgproc.cvtColor(lab, restored, Imgproc.COLOR_Lab2RGB);
            Mat hsv = new Mat();
            Imgproc.cvtColor(restored, hsv, Imgproc.COLOR_RGB2HSV);
            List<Mat> hCh = new ArrayList<>();
            Core.split(hsv, hCh);
            hCh.get(1).convertTo(hCh.get(1), CvType.CV_8UC1, 1.18, 0);
            Core.merge(hCh, hsv);
            Imgproc.cvtColor(hsv, restored, Imgproc.COLOR_HSV2RGB);
            Mat blur = new Mat();
            Imgproc.GaussianBlur(restored, blur, new Size(0, 0), 1.4);
            Core.addWeighted(restored, 1.45, blur, -0.45, 0, restored);
            Mat outRgba = new Mat();
            Imgproc.cvtColor(restored, outRgba, Imgproc.COLOR_RGB2RGBA);
            Bitmap out = Bitmap.createBitmap(outRgba.cols(), outRgba.rows(), Bitmap.Config.ARGB_8888);
            Utils.matToBitmap(outRgba, out);
            for (Mat m : ch) m.release();
            for (Mat m : hCh) m.release();
            rgba.release(); rgb.release(); smooth.release(); lab.release();
            restored.release(); hsv.release(); blur.release(); outRgba.release();
            return out;
        } catch (Exception e) {
            return adjustBrightnessContrast(src, 8f, 1.22f);
        }
    }

    /**
     * AI Sub-Pixel Corner Snapping: refines neural AI quad by sampling perpendicular Sobel edge gradients
     * (±6px along each of the 4 edges on a 300px map) and intersecting the snapped lines.
     * Clamps max corner shift to 3.5% of image dimension so it never jumps away from the AI quad.
     */
    public static PointF[] refineQuadSubPixel(Bitmap frame, PointF[] quad) {
        if (frame == null || quad == null || quad.length != 4) return quad;
        try {
            int w = frame.getWidth(), h = frame.getHeight();
            if (w < 32 || h < 32) return quad;
            float scale = Math.min(1f, 300f / Math.max(w, h));
            int sw = Math.max(48, Math.round(w * scale));
            int sh = Math.max(48, Math.round(h * scale));
            Bitmap small = Bitmap.createScaledBitmap(frame, sw, sh, true);
            int[] px = new int[sw * sh];
            small.getPixels(px, 0, sw, 0, 0, sw, sh);
            if (small != frame) small.recycle();

            // Multi-channel luminance + max-chroma gradient map
            int[] lum = new int[sw * sh];
            for (int i = 0; i < px.length; i++) {
                int c = px[i];
                lum[i] = (((c >> 16) & 0xFF) * 299 + ((c >> 8) & 0xFF) * 587 + (c & 0xFF) * 114) / 1000;
            }
            float[] grad = new float[sw * sh];
            for (int y = 1; y < sh - 1; y++) {
                int row = y * sw;
                for (int x = 1; x < sw - 1; x++) {
                    int gx = -lum[row - sw + x - 1] + lum[row - sw + x + 1]
                            - 2 * lum[row + x - 1] + 2 * lum[row + x + 1]
                            - lum[row + sw + x - 1] + lum[row + sw + x + 1];
                    int gy = -lum[row - sw + x - 1] - 2 * lum[row - sw + x] - lum[row - sw + x + 1]
                            + lum[row + sw + x - 1] + 2 * lum[row + sw + x] + lum[row + sw + x + 1];
                    grad[row + x] = (Math.abs(gx) + Math.abs(gy)) * 0.25f;
                }
            }

            float[] qx = new float[4], qy = new float[4];
            for (int k = 0; k < 4; k++) {
                qx[k] = quad[k].x * sw;
                qy[k] = quad[k].y * sh;
            }

            // For each edge (k -> (k+1)%4), estimate perpendicular offset in [-6, +6] px
            float[] lineA = new float[4], lineB = new float[4], lineC = new float[4];
            for (int k = 0; k < 4; k++) {
                int n = (k + 1) & 3;
                float dx = qx[n] - qx[k];
                float dy = qy[n] - qy[k];
                float len = (float) Math.hypot(dx, dy);
                if (len < 12f) return quad;
                float nx = -dy / len;
                float ny = dx / len;

                float bestOffset = 0f;
                float bestScore = -1f;
                for (int off = -6; off <= 6; off++) {
                    float sum = 0f;
                    int cnt = 0;
                    for (int s = 2; s <= 10; s++) {
                        float t = s / 12f;
                        int sx = Math.round(qx[k] + dx * t + nx * off);
                        int sy = Math.round(qy[k] + dy * t + ny * off);
                        if (sx >= 1 && sx < sw - 1 && sy >= 1 && sy < sh - 1) {
                            sum += grad[sy * sw + sx];
                            cnt++;
                        }
                    }
                    float avg = cnt > 0 ? sum / cnt : 0f;
                    // Slight preference for staying close to AI edge when tied
                    float penalized = avg - Math.abs(off) * 0.6f;
                    if (penalized > bestScore) {
                        bestScore = penalized;
                        bestOffset = off;
                    }
                }
                float shift = bestScore >= 28f ? bestOffset : 0f;
                float px0 = qx[k] + nx * shift;
                float py0 = qy[k] + ny * shift;
                // Line equation: nx * x + ny * y = nx * px0 + ny * py0
                lineA[k] = nx;
                lineB[k] = ny;
                lineC[k] = nx * px0 + ny * py0;
            }

            PointF[] out = new PointF[4];
            float maxShiftX = sw * 0.035f;
            float maxShiftY = sh * 0.035f;
            for (int k = 0; k < 4; k++) {
                int prev = (k + 3) & 3;
                float det = lineA[prev] * lineB[k] - lineA[k] * lineB[prev];
                float ix = qx[k], iy = qy[k];
                if (Math.abs(det) > 0.08f) {
                    float cx = (lineC[prev] * lineB[k] - lineC[k] * lineB[prev]) / det;
                    float cy = (lineA[prev] * lineC[k] - lineA[k] * lineC[prev]) / det;
                    if (Math.abs(cx - qx[k]) <= maxShiftX && Math.abs(cy - qy[k]) <= maxShiftY) {
                        ix = cx;
                        iy = cy;
                    }
                }
                out[k] = new PointF(
                        Math.max(0.005f, Math.min(0.995f, ix / sw)),
                        Math.max(0.005f, Math.min(0.995f, iy / sh))
                );
            }
            return out;
        } catch (Throwable ignored) {
            return quad;
        }
    }

    /**
     * AI Curved / Folded Page Dewarping:
     * Measures vertical top/bottom page arch profile across 16 columns, fits a smooth quadratic curve
     * + cylindrical book-spine unwrap, flattens dark spine shadows, and remaps with cubic interpolation.
     */
    public static Bitmap dewarpCurvedDocument(Bitmap src) {
        if (src == null) return null;
        int w = src.getWidth(), h = src.getHeight();
        if (w < 64 || h < 64 || (long) w * h > 4_000_000 || Math.max(w,h) > 4000) return src;
        try {
            // 1) Estimate paper top/bottom arch profile on downscaled grayscale copy
            int sw = 160;
            int sh = Math.max(64, Math.round((float) h * sw / w));
            Bitmap small = Bitmap.createScaledBitmap(src, sw, sh, true);
            int[] px = new int[sw * sh];
            small.getPixels(px, 0, sw, 0, 0, sw, sh);
            if (small != src) small.recycle();

            int cols = 16;
            float[] topY = new float[cols];
            float[] botY = new float[cols];
            for (int c = 0; c < cols; c++) {
                int x = Math.min(sw - 1, Math.round((c + 0.5f) * sw / cols));
                int tFound = -1, bFound = -1;
                for (int y = 1; y < sh / 3; y++) {
                    int col = px[y * sw + x];
                    int lum = (((col >> 16) & 0xFF) * 299 + ((col >> 8) & 0xFF) * 587 + (col & 0xFF) * 114) / 1000;
                    if (lum > 115) { tFound = y; break; }
                }
                for (int y = sh - 2; y > (sh * 2) / 3; y--) {
                    int col = px[y * sw + x];
                    int lum = (((col >> 16) & 0xFF) * 299 + ((col >> 8) & 0xFF) * 587 + (col & 0xFF) * 114) / 1000;
                    if (lum > 115) { bFound = y; break; }
                }
                if (tFound < 0 || bFound < 0) return src;
                topY[c] = tFound / (float) sh;
                botY[c] = bFound / (float) sh;
            }

            // Compute symmetric arch amplitude (center vs edges)
            float edgeTop = (topY[0] + topY[1] + topY[cols - 2] + topY[cols - 1]) * 0.25f;
            float midTop = (topY[cols / 2 - 1] + topY[cols / 2]) * 0.5f;
            float edgeBot = (botY[0] + botY[1] + botY[cols - 2] + botY[cols - 1]) * 0.25f;
            float midBot = (botY[cols / 2 - 1] + botY[cols / 2]) * 0.5f;

            float archTop = Math.max(-0.07f, Math.min(0.07f, midTop - edgeTop));
            float archBot = Math.max(-0.07f, Math.min(0.07f, midBot - edgeBot));
            if (!BookDewarpEvidence.hasArch(midTop - edgeTop, midBot - edgeBot)) return src;

            if (ensureOpenCV()) {
                Mat rgba = new Mat();
                Utils.bitmapToMat(src, rgba);
                Mat mapX = new Mat(h, w, CvType.CV_32FC1);
                Mat mapY = new Mat(h, w, CvType.CV_32FC1);
                float[] mxBuf = new float[w * h];
                float[] myBuf = new float[w * h];

                for (int y = 0; y < h; y++) {
                    float ny = y / (float) (h - 1); // 0..1
                    int rowOff = y * w;
                    for (int x = 0; x < w; x++) {
                        float nx = (x / (float) (w - 1)) * 2f - 1f; // -1..1
                        float parabola = 1f - nx * nx; // 1 at center, 0 at edges
                        // Preserve horizontal geometry; only the vertical arch is measured.
                        float sxNorm = nx;
                        float srcX = ((sxNorm + 1f) * 0.5f) * (w - 1);
                        // Quadratic vertical arch flatten
                        float yShift = ((1f - ny) * archTop + ny * archBot) * parabola * h;
                        float srcY = y + yShift;
                        mxBuf[rowOff + x] = Math.max(0f, Math.min(w - 1f, srcX));
                        myBuf[rowOff + x] = Math.max(0f, Math.min(h - 1f, srcY));
                    }
                }
                mapX.put(0, 0, mxBuf);
                mapY.put(0, 0, myBuf);

                Mat remapped = new Mat();
                Imgproc.remap(rgba, remapped, mapX, mapY, Imgproc.INTER_CUBIC, Core.BORDER_REPLICATE, new org.opencv.core.Scalar(0));

                // Flatten dark spine shadow gently via illumination division
                Mat rgb = new Mat();
                Imgproc.cvtColor(remapped, rgb, Imgproc.COLOR_RGBA2RGB);
                Mat flat = removeDocumentShadowsRgb(rgb, 0.72);
                Mat outRgba = new Mat();
                Imgproc.cvtColor(flat, outRgba, Imgproc.COLOR_RGB2RGBA);
                Bitmap out = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888);
                Utils.matToBitmap(outRgba, out);

                rgba.release(); mapX.release(); mapY.release(); remapped.release();
                rgb.release(); flat.release(); outRgba.release();
                return out;
            }
            return src;
        } catch (Exception | OutOfMemoryError e) {
            return src;
        }
    }

    /**
     * AI Super Filter (🌟 AI সুপার ফিল্টার):
     * 2-scale morphological illumination division (medium kernel erases creases/wrinkles,
     * large kernel erases broad phone/hand shadows) + specular glare recovery + LAB CLAHE
     * + color vibrancy + bilateral edge-preserving text sharpening.
     */
    public static Bitmap applyAiSuperFilter(Bitmap src) {
        if (src == null) return null;
        if (!ensureOpenCV()) return adjustBrightnessContrast(src, 10f, 1.24f);
        try {
            Mat rgba = new Mat();
            Utils.bitmapToMat(src, rgba);
            Mat rgb = new Mat();
            Imgproc.cvtColor(rgba, rgb, Imgproc.COLOR_RGBA2RGB);

            // Scale 1: Medium morphological background (erases local folds, wrinkles & creases)
            int kMed = Math.max(11, ((Math.min(rgb.cols(), rgb.rows()) / 70) | 1));
            kMed = Math.min(25, kMed);
            Mat k1 = Imgproc.getStructuringElement(Imgproc.MORPH_ELLIPSE, new Size(kMed, kMed));
            Mat bgMed = new Mat();
            Imgproc.morphologyEx(rgb, bgMed, Imgproc.MORPH_CLOSE, k1);
            Imgproc.GaussianBlur(bgMed, bgMed, new Size(kMed, kMed), 0);

            // Scale 2: Large morphological background (erases broad phone/hand shadows)
            int kBig = Math.max(31, ((Math.min(rgb.cols(), rgb.rows()) / 24) | 1));
            kBig = Math.min(61, kBig);
            Mat k2 = Imgproc.getStructuringElement(Imgproc.MORPH_ELLIPSE, new Size(kBig, kBig));
            Mat bgBig = new Mat();
            Imgproc.morphologyEx(rgb, bgBig, Imgproc.MORPH_CLOSE, k2);
            Imgproc.GaussianBlur(bgBig, bgBig, new Size(kBig, kBig), 0);

            // Fuse 2-scale background & divide
            Mat bg = new Mat();
            Core.addWeighted(bgMed, 0.45, bgBig, 0.55, 0, bg);

            Mat rgbF = new Mat(), bgF = new Mat(), norm = new Mat();
            rgb.convertTo(rgbF, CvType.CV_32FC3);
            bg.convertTo(bgF, CvType.CV_32FC3);
            Core.max(bgF, new org.opencv.core.Scalar(28.0, 28.0, 28.0), bgF);
            Core.divide(rgbF, bgF, norm, 248.0);
            Mat flat = new Mat();
            norm.convertTo(flat, CvType.CV_8UC3);

            // Blend 82% flattened + 18% original to keep natural paper tone & stamps
            Mat blended = new Mat();
            Core.addWeighted(flat, 0.82, rgb, 0.18, 0, blended);

            // LAB CLAHE contrast & glare recovery
            Mat lab = new Mat();
            Imgproc.cvtColor(blended, lab, Imgproc.COLOR_RGB2Lab);
            List<Mat> ch = new ArrayList<>();
            Core.split(lab, ch);
            Imgproc.createCLAHE(2.0, new Size(8, 8)).apply(ch.get(0), ch.get(0));
            Core.merge(ch, lab);
            Mat enhanced = new Mat();
            Imgproc.cvtColor(lab, enhanced, Imgproc.COLOR_Lab2RGB);

            // Mild saturation boost for crisp colored stamps/seals/headers
            Mat hsv = new Mat();
            Imgproc.cvtColor(enhanced, hsv, Imgproc.COLOR_RGB2HSV);
            List<Mat> hCh = new ArrayList<>();
            Core.split(hsv, hCh);
            hCh.get(1).convertTo(hCh.get(1), CvType.CV_8UC1, 1.15, 0);
            Core.merge(hCh, hsv);
            Imgproc.cvtColor(hsv, enhanced, Imgproc.COLOR_HSV2RGB);

            // Edge-preserving bilateral denoise + crisp text unsharp mask
            Mat smooth = new Mat();
            Imgproc.bilateralFilter(enhanced, smooth, 5, 35, 35);
            Mat blur = new Mat();
            Imgproc.GaussianBlur(smooth, blur, new Size(0, 0), 1.2);
            Mat sharp = new Mat();
            Core.addWeighted(smooth, 1.55, blur, -0.55, 0, sharp);

            Mat outRgba = new Mat();
            Imgproc.cvtColor(sharp, outRgba, Imgproc.COLOR_RGB2RGBA);
            Bitmap out = Bitmap.createBitmap(outRgba.cols(), outRgba.rows(), Bitmap.Config.ARGB_8888);
            Utils.matToBitmap(outRgba, out);

            for (Mat m : ch) m.release();
            for (Mat m : hCh) m.release();
            rgba.release(); rgb.release(); k1.release(); bgMed.release();
            k2.release(); bgBig.release(); bg.release(); rgbF.release();
            bgF.release(); norm.release(); flat.release(); blended.release();
            lab.release(); enhanced.release(); hsv.release(); smooth.release();
            blur.release(); sharp.release(); outRgba.release();
            return out;
        } catch (Exception e) {
            return adjustBrightnessContrast(src, 10f, 1.24f);
        }
    }
}
