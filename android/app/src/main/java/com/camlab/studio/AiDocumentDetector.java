package com.camlab.studio;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.PointF;

import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.nio.FloatBuffer;
import java.util.Arrays;
import java.util.Collections;
import java.util.Comparator;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

import ai.onnxruntime.OnnxTensor;
import ai.onnxruntime.OrtEnvironment;
import ai.onnxruntime.OrtSession;

/**
 * Offline Neural AI Document Corner Detector for camlab (Android).
 * Runs Apache-2.0 DocAligner LCNet-100 BiFPN (256x256 BGR -> 4-corner heatmaps)
 * locally via ONNX Runtime CPU with zero network calls.
 */
public final class AiDocumentDetector {

    private static final String MODEL_ASSET = "doc_aligner_lcnet100.onnx";
    private static final int INPUT_SIZE = 256;
    private static final float HEATMAP_THRESHOLD = 0.30f;

    private static final Object INIT_LOCK = new Object();
    private static final Object INFER_LOCK = new Object();
    private static final ExecutorService WARMUP_EXEC = Executors.newSingleThreadExecutor();

    private static volatile OrtEnvironment ortEnv = null;
    private static volatile OrtSession ortSession = null;
    private static volatile boolean initAttempted = false;
    private static volatile boolean modelReady = false;
    private static volatile Context appContext = null;

    // Reusable buffers guarded by INFER_LOCK to avoid GC churn during live camera analysis
    private static final int[] PIXEL_BUF = new int[INPUT_SIZE * INPUT_SIZE];
    private static final float[] INPUT_TENSOR_BUF = new float[3 * INPUT_SIZE * INPUT_SIZE];

    public static final class AiQuadResult {
        public final PointF[] quad;      // Ordered [TL, TR, BR, BL] in [0..1]
        public final float confidence;   // Average peak corner probability [0..1]

        public AiQuadResult(PointF[] quad, float confidence) {
            this.quad = quad;
            this.confidence = confidence;
        }
    }

    private AiDocumentDetector() {}

    /**
     * Loads the bundled ONNX model in the background so live scanning starts instantly.
     */
    public static void warmUpAsync(Context ctx) {
        if (ctx != null) {
            appContext = ctx.getApplicationContext();
        }
        if (modelReady || initAttempted) return;
        WARMUP_EXEC.execute(() -> ensureLoaded(appContext));
    }

    public static boolean isReady() {
        return modelReady && ortSession != null;
    }

    public static boolean ensureLoaded(Context ctx) {
        if (ctx != null) {
            appContext = ctx.getApplicationContext();
        }
        if (modelReady && ortSession != null) return true;
        synchronized (INIT_LOCK) {
            if (modelReady && ortSession != null) return true;
            if (appContext == null) return false;
            initAttempted = true;
            try (InputStream is = appContext.getAssets().open(MODEL_ASSET);
                 ByteArrayOutputStream baos = new ByteArrayOutputStream(5 * 1024 * 1024)) {
                byte[] chunk = new byte[32768];
                int n;
                while ((n = is.read(chunk)) > 0) {
                    baos.write(chunk, 0, n);
                }
                byte[] modelBytes = baos.toByteArray();
                ortEnv = OrtEnvironment.getEnvironment();
                OrtSession.SessionOptions opts = new OrtSession.SessionOptions();
                opts.setIntraOpNumThreads(2);
                opts.setOptimizationLevel(OrtSession.SessionOptions.OptLevel.ALL_OPT);
                ortSession = ortEnv.createSession(modelBytes, opts);
                modelReady = true;
                return true;
            } catch (Throwable t) {
                modelReady = false;
                return false;
            }
        }
    }

    /**
     * Runs neural document corner detection on any Bitmap (camera frame or high-res photo).
     * Returns null if model is unavailable, no document is confidently detected, or geometry is invalid.
     */
    public static AiQuadResult detectQuad(Bitmap frame) {
        if (frame == null) return null;
        if (!modelReady) {
            if (appContext != null && !initAttempted) {
                ensureLoaded(appContext);
            }
            if (!modelReady || ortSession == null || ortEnv == null) return null;
        }

        synchronized (INFER_LOCK) {
            if (!modelReady || ortSession == null || ortEnv == null) return null;
            Bitmap scaled = null;
            try {
                scaled = Bitmap.createScaledBitmap(frame, INPUT_SIZE, INPUT_SIZE, true);
                scaled.getPixels(PIXEL_BUF, 0, INPUT_SIZE, 0, 0, INPUT_SIZE, INPUT_SIZE);

                // DocAligner expects BGR float32 in [0..1] CHW layout [1, 3, 256, 256]
                final int plane = INPUT_SIZE * INPUT_SIZE;
                final float inv255 = 1.0f / 255.0f;
                for (int i = 0; i < plane; i++) {
                    int px = PIXEL_BUF[i];
                    INPUT_TENSOR_BUF[i] = (px & 0xFF) * inv255;                  // B
                    INPUT_TENSOR_BUF[plane + i] = ((px >> 8) & 0xFF) * inv255;   // G
                    INPUT_TENSOR_BUF[plane * 2 + i] = ((px >> 16) & 0xFF) * inv255; // R
                }

                long[] inputShape = new long[]{1, 3, INPUT_SIZE, INPUT_SIZE};
                FloatBuffer fb = FloatBuffer.wrap(INPUT_TENSOR_BUF);
                try (OnnxTensor inputTensor = OnnxTensor.createTensor(ortEnv, fb, inputShape);
                     OrtSession.Result res = ortSession.run(Collections.singletonMap("img", inputTensor))) {
                    if (res.size() == 0) return null;
                    OnnxTensor outTensor = (OnnxTensor) res.get(0);
                    long[] outShape = outTensor.getInfo().getShape();
                    if (outShape == null || outShape.length != 4 || outShape[1] < 4) return null;

                    int hmH = (int) outShape[2];
                    int hmW = (int) outShape[3];
                    FloatBuffer outBuf = outTensor.getFloatBuffer();
                    float[] hm = new float[outBuf.remaining()];
                    outBuf.get(hm);

                    return decodeHeatmaps(hm, hmW, hmH);
                }
            } catch (Throwable t) {
                return null;
            } finally {
                if (scaled != null && scaled != frame) {
                    scaled.recycle();
                }
            }
        }
    }

    /**
     * Decodes 4-channel corner heatmaps using largest connected component weighted centroid
     * (matching DocAligner postprocessing) and validates quad geometry.
     */
    private static AiQuadResult decodeHeatmaps(float[] hm, int hmW, int hmH) {
        int plane = hmW * hmH;
        if (plane <= 0 || hm.length < plane * 4) return null;

        PointF[] rawCorners = new PointF[4];
        float confSum = 0f;
        boolean[] visited = new boolean[plane];
        int[] queue = new int[plane];

        for (int ch = 0; ch < 4; ch++) {
            Arrays.fill(visited, false);
            int base = ch * plane;

            int bestCompSize = 0;
            float bestCompPeak = 0f;
            double bestCx = 0.0, bestCy = 0.0;

            for (int idx = 0; idx < plane; idx++) {
                float v0 = hm[base + idx];
                if (v0 < HEATMAP_THRESHOLD || visited[idx]) continue;

                int qHead = 0, qTail = 0;
                queue[qTail++] = idx;
                visited[idx] = true;

                int compSize = 0;
                float compPeak = 0f;
                double sumX = 0.0, sumY = 0.0, sumW = 0.0;

                while (qHead < qTail) {
                    int cur = queue[qHead++];
                    float val = hm[base + cur];
                    int x = cur % hmW;
                    int y = cur / hmW;
                    compSize++;
                    if (val > compPeak) compPeak = val;
                    sumX += x * (double) val;
                    sumY += y * (double) val;
                    sumW += val;

                    if (x > 0) {
                        int n = cur - 1;
                        if (!visited[n] && hm[base + n] >= HEATMAP_THRESHOLD) {
                            visited[n] = true;
                            queue[qTail++] = n;
                        }
                    }
                    if (x < hmW - 1) {
                        int n = cur + 1;
                        if (!visited[n] && hm[base + n] >= HEATMAP_THRESHOLD) {
                            visited[n] = true;
                            queue[qTail++] = n;
                        }
                    }
                    if (y > 0) {
                        int n = cur - hmW;
                        if (!visited[n] && hm[base + n] >= HEATMAP_THRESHOLD) {
                            visited[n] = true;
                            queue[qTail++] = n;
                        }
                    }
                    if (y < hmH - 1) {
                        int n = cur + hmW;
                        if (!visited[n] && hm[base + n] >= HEATMAP_THRESHOLD) {
                            visited[n] = true;
                            queue[qTail++] = n;
                        }
                    }
                }

                if (compSize > bestCompSize || (compSize == bestCompSize && compPeak > bestCompPeak)) {
                    bestCompSize = compSize;
                    bestCompPeak = compPeak;
                    bestCx = sumW > 1e-6 ? (sumX / sumW) : 0.0;
                    bestCy = sumW > 1e-6 ? (sumY / sumW) : 0.0;
                }
            }

            if (bestCompSize == 0 || bestCompPeak < HEATMAP_THRESHOLD) {
                return null;
            }
            float nx = Math.max(0.005f, Math.min(0.995f, (float) ((bestCx + 0.5) / hmW)));
            float ny = Math.max(0.005f, Math.min(0.995f, (float) ((bestCy + 0.5) / hmH)));
            rawCorners[ch] = new PointF(nx, ny);
            confSum += bestCompPeak;
        }

        PointF[] ordered = orderClockwise(rawCorners);
        if (!isValidQuad(ordered)) return null;
        return new AiQuadResult(ordered, confSum * 0.25f);
    }

    private static PointF[] orderClockwise(PointF[] pts) {
        PointF[] copy = Arrays.copyOf(pts, 4);
        PointF[] out = new PointF[4];
        Arrays.sort(copy, Comparator.comparingDouble(p -> p.x + p.y));
        out[0] = copy[0]; // TL
        out[2] = copy[3]; // BR
        Arrays.sort(copy, Comparator.comparingDouble(p -> p.y - p.x));
        out[1] = copy[0]; // TR
        out[3] = copy[3]; // BL
        return out;
    }

    private static boolean isValidQuad(PointF[] q) {
        double area = 0.0;
        for (int i = 0; i < 4; i++) {
            PointF p1 = q[i], p2 = q[(i + 1) % 4];
            area += (p1.x * p2.y - p2.x * p1.y);
        }
        area = Math.abs(area) * 0.5;
        if (area < 0.06 || area > 0.99) return false;

        double avgW = (Math.hypot(q[1].x - q[0].x, q[1].y - q[0].y) + Math.hypot(q[2].x - q[3].x, q[2].y - q[3].y)) * 0.5;
        double avgH = (Math.hypot(q[3].x - q[0].x, q[3].y - q[0].y) + Math.hypot(q[2].x - q[1].x, q[2].y - q[1].y)) * 0.5;
        if (avgW < 0.16 || avgH < 0.16) return false;

        for (int i = 0; i < 4; i++) {
            PointF prev = q[(i + 3) % 4], cur = q[i], next = q[(i + 1) % 4];
            double ax = prev.x - cur.x, ay = prev.y - cur.y;
            double bx = next.x - cur.x, by = next.y - cur.y;
            double la = Math.hypot(ax, ay), lb = Math.hypot(bx, by);
            if (la < 1e-3 || lb < 1e-3) return false;
            double cos = Math.max(-1.0, Math.min(1.0, (ax * bx + ay * by) / (la * lb)));
            double ang = Math.toDegrees(Math.acos(cos));
            if (ang < 36.0 || ang > 144.0) return false;
        }
        return true;
    }
}
