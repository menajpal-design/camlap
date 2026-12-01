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
import ai.onnxruntime.OnnxValue;
import ai.onnxruntime.OrtEnvironment;
import ai.onnxruntime.OrtSession;

/**
 * Dual-Brain Offline Neural AI Document Corner Detector for camlab (Android).
 * Brain #1 (Primary): Apache-2.0 DocAligner FastViT-T8 BiFPN (13.2 MB Vision Transformer, 4-corner heatmaps)
 * Brain #2 (Fallback): Apache-2.0 DocAligner LCNet-050 Multi-Decoder Point Regressor (4.9 MB direct 4-corner + has_obj)
 * Runs 100% locally via ONNX Runtime CPU with zero network calls.
 */
public final class AiDocumentDetector {

    private static final String MODEL_HEATMAP_ASSET = "doc_aligner_fastvit_t8.onnx";
    private static final String MODEL_POINT_ASSET = "doc_aligner_point_lcnet050.onnx";
    private static final int INPUT_SIZE = 256;
    private static final float MIN_CORNER_PEAK = 0.18f;
    private static final float MIN_AVG_PEAK = 0.28f;
    private static final float MIN_POINT_OBJ_CONF = 0.45f;

    private static final Object INIT_LOCK = new Object();
    private static final Object INFER_LOCK = new Object();
    private static final ExecutorService WARMUP_EXEC = Executors.newSingleThreadExecutor();

    private static volatile OrtEnvironment ortEnv = null;
    private static volatile OrtSession heatmapSession = null;
    private static volatile OrtSession pointSession = null;
    private static volatile boolean initStarted = false;
    private static volatile boolean initDone = false;
    private static volatile Context appContext = null;

    // Reusable buffers guarded by INFER_LOCK to avoid GC churn during live camera analysis
    private static final int[] PIXEL_BUF = new int[INPUT_SIZE * INPUT_SIZE];
    private static final float[] INPUT_TENSOR_BUF = new float[3 * INPUT_SIZE * INPUT_SIZE];

    public static final class AiQuadResult {
        public final PointF[] quad;      // Ordered [TL, TR, BR, BL] in [0..1]
        public final float confidence;   // Confidence score [0..1]
        public final String engineTag;   // "FastViT" or "PointAI"

        public AiQuadResult(PointF[] quad, float confidence, String engineTag) {
            this.quad = quad;
            this.confidence = confidence;
            this.engineTag = engineTag;
        }
    }

    private AiDocumentDetector() {}

    public static void warmUpAsync(Context ctx) {
        if (ctx != null) {
            appContext = ctx.getApplicationContext();
        }
        if (initDone || initStarted) return;
        initStarted = true;
        WARMUP_EXEC.execute(() -> ensureLoaded(appContext));
    }

    public static boolean isReady() {
        return heatmapSession != null || pointSession != null;
    }

    private static byte[] readAssetBytes(Context ctx, String assetName) throws Exception {
        try (InputStream is = ctx.getAssets().open(assetName);
             ByteArrayOutputStream baos = new ByteArrayOutputStream(4 * 1024 * 1024)) {
            byte[] chunk = new byte[65536];
            int n;
            while ((n = is.read(chunk)) > 0) {
                baos.write(chunk, 0, n);
            }
            return baos.toByteArray();
        }
    }

    public static boolean ensureLoaded(Context ctx) {
        if (ctx != null) {
            appContext = ctx.getApplicationContext();
        }
        if (initDone && isReady()) return true;
        synchronized (INIT_LOCK) {
            if (initDone && isReady()) return true;
            if (appContext == null) return false;
            try {
                if (ortEnv == null) {
                    ortEnv = OrtEnvironment.getEnvironment();
                }
                // Load fast Point Regressor first (~80ms) so live AI locks almost immediately!
                if (pointSession == null) {
                    try {
                        byte[] ptBytes = readAssetBytes(appContext, MODEL_POINT_ASSET);
                        OrtSession.SessionOptions optsPt = new OrtSession.SessionOptions();
                        optsPt.setIntraOpNumThreads(2);
                        optsPt.setOptimizationLevel(OrtSession.SessionOptions.OptLevel.ALL_OPT);
                        pointSession = ortEnv.createSession(ptBytes, optsPt);
                    } catch (Throwable ignored) {
                        pointSession = null;
                    }
                }
                // Load flagship FastViT-T8 Vision Transformer Heatmap model
                if (heatmapSession == null) {
                    try {
                        byte[] hmBytes = readAssetBytes(appContext, MODEL_HEATMAP_ASSET);
                        OrtSession.SessionOptions optsHm = new OrtSession.SessionOptions();
                        optsHm.setIntraOpNumThreads(2);
                        optsHm.setOptimizationLevel(OrtSession.SessionOptions.OptLevel.ALL_OPT);
                        heatmapSession = ortEnv.createSession(hmBytes, optsHm);
                    } catch (Throwable ignored) {
                        heatmapSession = null;
                    }
                }
                initDone = true;
                return isReady();
            } catch (Throwable t) {
                initDone = true;
                return isReady();
            }
        }
    }

    /**
     * Runs Dual-Brain neural document corner detection on any Bitmap (camera frame or full-res photo).
     * Tries FastViT-T8 Vision Transformer first, then falls back to LCNet-050 Point Regressor.
     */
    public static AiQuadResult detectQuad(Bitmap frame) {
        if (frame == null) return null;
        if (!isReady()) {
            if (appContext != null && !initStarted) {
                warmUpAsync(appContext);
            }
            return null;
        }

        synchronized (INFER_LOCK) {
            if (ortEnv == null || !isReady()) return null;
            Bitmap scaled = null;
            try {
                scaled = Bitmap.createScaledBitmap(frame, INPUT_SIZE, INPUT_SIZE, true);
                scaled.getPixels(PIXEL_BUF, 0, INPUT_SIZE, 0, 0, INPUT_SIZE, INPUT_SIZE);

                // DocAligner expects BGR float32 [0..1] CHW layout [1, 3, 256, 256]
                final int plane = INPUT_SIZE * INPUT_SIZE;
                final float inv255 = 1.0f / 255.0f;
                for (int i = 0; i < plane; i++) {
                    int px = PIXEL_BUF[i];
                    INPUT_TENSOR_BUF[i] = (px & 0xFF) * inv255;                     // B
                    INPUT_TENSOR_BUF[plane + i] = ((px >> 8) & 0xFF) * inv255;      // G
                    INPUT_TENSOR_BUF[plane * 2 + i] = ((px >> 16) & 0xFF) * inv255; // R
                }

                long[] inputShape = new long[]{1, 3, INPUT_SIZE, INPUT_SIZE};
                FloatBuffer fb = FloatBuffer.wrap(INPUT_TENSOR_BUF);
                try (OnnxTensor inputTensor = OnnxTensor.createTensor(ortEnv, fb, inputShape)) {
                    // Brain #1: FastViT-T8 Vision Transformer Heatmap
                    AiQuadResult hmRes = null;
                    if (heatmapSession != null) {
                        hmRes = runHeatmapSession(heatmapSession, inputTensor);
                        if (hmRes != null && hmRes.confidence >= 0.40f) {
                            return hmRes;
                        }
                    }

                    // Brain #2: LCNet-050 Direct Point Regressor (handles clipped/shadowed corners cleanly!)
                    AiQuadResult ptRes = null;
                    if (pointSession != null) {
                        ptRes = runPointSession(pointSession, inputTensor);
                    }

                    if (hmRes != null && ptRes != null) {
                        return hmRes.confidence >= ptRes.confidence * 0.85f ? hmRes : ptRes;
                    }
                    return hmRes != null ? hmRes : ptRes;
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

    private static AiQuadResult runHeatmapSession(OrtSession sess, OnnxTensor inputTensor) {
        try (OrtSession.Result res = sess.run(Collections.singletonMap("img", inputTensor))) {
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
        } catch (Throwable t) {
            return null;
        }
    }

    private static AiQuadResult runPointSession(OrtSession sess, OnnxTensor inputTensor) {
        try (OrtSession.Result res = sess.run(Collections.singletonMap("img", inputTensor))) {
            if (res.size() < 1) return null;
            float[] ptsArr = null;
            float hasObj = 1.0f;

            java.util.Optional<OnnxValue> ptsOpt = res.get("points");
            java.util.Optional<OnnxValue> objOpt = res.get("has_obj");
            if (ptsOpt.isPresent()) {
                FloatBuffer pb = ((OnnxTensor) ptsOpt.get()).getFloatBuffer();
                ptsArr = new float[pb.remaining()];
                pb.get(ptsArr);
            } else {
                FloatBuffer pb = ((OnnxTensor) res.get(0)).getFloatBuffer();
                ptsArr = new float[pb.remaining()];
                pb.get(ptsArr);
            }
            if (objOpt.isPresent()) {
                FloatBuffer ob = ((OnnxTensor) objOpt.get()).getFloatBuffer();
                if (ob.remaining() >= 1) hasObj = ob.get(0);
            } else if (res.size() >= 2) {
                FloatBuffer ob = ((OnnxTensor) res.get(1)).getFloatBuffer();
                if (ob.remaining() >= 1) hasObj = ob.get(0);
            }

            if (hasObj < MIN_POINT_OBJ_CONF || ptsArr == null || ptsArr.length < 8) {
                return null;
            }
            PointF[] raw = new PointF[4];
            for (int i = 0; i < 4; i++) {
                float nx = Math.max(0.005f, Math.min(0.995f, ptsArr[i * 2]));
                float ny = Math.max(0.005f, Math.min(0.995f, ptsArr[i * 2 + 1]));
                raw[i] = new PointF(nx, ny);
            }
            PointF[] ordered = orderClockwise(raw);
            if (!isValidQuad(ordered)) return null;
            return new AiQuadResult(ordered, hasObj, "PointAI");
        } catch (Throwable t) {
            return null;
        }
    }

    /**
     * Decodes 4-channel corner heatmaps using peak-adaptive connected-component weighted centroid.
     */
    private static AiQuadResult decodeHeatmaps(float[] hm, int hmW, int hmH) {
        int plane = hmW * hmH;
        if (plane <= 0 || hm.length < plane * 4) return null;

        PointF[] rawCorners = new PointF[4];
        float confSum = 0f;
        boolean[] visited = new boolean[plane];
        int[] queue = new int[plane];

        for (int ch = 0; ch < 4; ch++) {
            int base = ch * plane;

            // Find peak activation in this channel first
            float chMax = 0f;
            int peakIdx = -1;
            for (int idx = 0; idx < plane; idx++) {
                float v = hm[base + idx];
                if (v > chMax) {
                    chMax = v;
                    peakIdx = idx;
                }
            }
            if (peakIdx < 0 || chMax < MIN_CORNER_PEAK) {
                return null;
            }

            // Flood-fill around peak with adaptive threshold to get subpixel centroid cleanly
            float thr = Math.max(MIN_CORNER_PEAK, chMax * 0.45f);
            Arrays.fill(visited, false);
            int qHead = 0, qTail = 0;
            queue[qTail++] = peakIdx;
            visited[peakIdx] = true;

            double sumX = 0.0, sumY = 0.0, sumW = 0.0;
            while (qHead < qTail) {
                int cur = queue[qHead++];
                float val = hm[base + cur];
                int x = cur % hmW;
                int y = cur / hmW;
                sumX += x * (double) val;
                sumY += y * (double) val;
                sumW += val;

                if (x > 0 && !visited[cur - 1] && hm[base + cur - 1] >= thr) {
                    visited[cur - 1] = true;
                    queue[qTail++] = cur - 1;
                }
                if (x < hmW - 1 && !visited[cur + 1] && hm[base + cur + 1] >= thr) {
                    visited[cur + 1] = true;
                    queue[qTail++] = cur + 1;
                }
                if (y > 0 && !visited[cur - hmW] && hm[base + cur - hmW] >= thr) {
                    visited[cur - hmW] = true;
                    queue[qTail++] = cur - hmW;
                }
                if (y < hmH - 1 && !visited[cur + hmW] && hm[base + cur + hmW] >= thr) {
                    visited[cur + hmW] = true;
                    queue[qTail++] = cur + hmW;
                }
            }

            double cx = sumW > 1e-6 ? (sumX / sumW) : (peakIdx % hmW);
            double cy = sumW > 1e-6 ? (sumY / sumW) : (peakIdx / hmW);
            float nx = Math.max(0.005f, Math.min(0.995f, (float) ((cx + 0.5) / hmW)));
            float ny = Math.max(0.005f, Math.min(0.995f, (float) ((cy + 0.5) / hmH)));
            rawCorners[ch] = new PointF(nx, ny);
            confSum += chMax;
        }

        float avgConf = confSum * 0.25f;
        if (avgConf < MIN_AVG_PEAK) return null;

        PointF[] ordered = orderClockwise(rawCorners);
        if (!isValidQuad(ordered)) return null;
        return new AiQuadResult(ordered, avgConf, "FastViT");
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
        if (area < 0.04 || area > 0.995) return false;

        double avgW = (Math.hypot(q[1].x - q[0].x, q[1].y - q[0].y) + Math.hypot(q[2].x - q[3].x, q[2].y - q[3].y)) * 0.5;
        double avgH = (Math.hypot(q[3].x - q[0].x, q[3].y - q[0].y) + Math.hypot(q[2].x - q[1].x, q[2].y - q[1].y)) * 0.5;
        if (avgW < 0.14 || avgH < 0.14) return false;

        for (int i = 0; i < 4; i++) {
            PointF prev = q[(i + 3) % 4], cur = q[i], next = q[(i + 1) % 4];
            double ax = prev.x - cur.x, ay = prev.y - cur.y;
            double bx = next.x - cur.x, by = next.y - cur.y;
            double la = Math.hypot(ax, ay), lb = Math.hypot(bx, by);
            if (la < 1e-3 || lb < 1e-3) return false;
            double cos = Math.max(-1.0, Math.min(1.0, (ax * bx + ay * by) / (la * lb)));
            double ang = Math.toDegrees(Math.acos(cos));
            if (ang < 30.0 || ang > 150.0) return false;
        }
        return true;
    }
}
