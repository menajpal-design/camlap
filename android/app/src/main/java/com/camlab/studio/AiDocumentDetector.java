package com.camlab.studio;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.PointF;

import java.io.File;
import java.io.FileOutputStream;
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
 * Quad-Brain Offline Neural AI Document Detector for camlab (Android — 277 MB Total Local AI Brain):
 *   Brain #1 (83.1 MB): Apache-2.0 DocAligner FastViT-SA24 BiFPN (Flagship 24-layer Self-Attention Transformer)
 *   Brain #2 (176.0 MB): Apache-2.0 U2-Net Deep Salient Document Segmentation (320x320 mask -> 4 corners)
 *   Brain #3 (13.2 MB): Apache-2.0 DocAligner FastViT-T8 BiFPN (Fast Live Camera Transformer)
 *   Brain #4 (4.9 MB):  Apache-2.0 DocAligner LCNet-050 Multi-Decoder Point Regressor (Instant Direct 4-Corner)
 *
 * Extracts large ONNX models once to app internal filesDir and loads via native file path (zero Java heap OOM).
 */
public final class AiDocumentDetector {

    private static final String MODEL_SA24_ASSET = "doc_aligner_fastvit_sa24.onnx";
    private static final String MODEL_U2NET_ASSET = "u2net.onnx";
    private static final String MODEL_T8_ASSET = "doc_aligner_fastvit_t8.onnx";
    private static final String MODEL_POINT_ASSET = "doc_aligner_point_lcnet050.onnx";

    private static final int DOC_INPUT_SIZE = 256;
    private static final int U2_INPUT_SIZE = 320;
    private static final float MIN_CORNER_PEAK = 0.18f;
    private static final float MIN_AVG_PEAK = 0.28f;
    private static final float MIN_POINT_OBJ_CONF = 0.45f;

    private static final Object INIT_LOCK = new Object();
    private static final Object INFER_LOCK = new Object();
    private static final ExecutorService WARMUP_EXEC = Executors.newSingleThreadExecutor();

    private static volatile OrtEnvironment ortEnv = null;
    private static volatile OrtSession sa24Session = null;
    private static volatile OrtSession u2netSession = null;
    private static volatile OrtSession t8Session = null;
    private static volatile OrtSession pointSession = null;
    private static volatile boolean initStarted = false;
    private static volatile boolean initDone = false;
    private static volatile Context appContext = null;

    // Reusable buffers guarded by INFER_LOCK
    private static final int[] PIXEL_BUF_256 = new int[DOC_INPUT_SIZE * DOC_INPUT_SIZE];
    private static final float[] INPUT_BUF_256 = new float[3 * DOC_INPUT_SIZE * DOC_INPUT_SIZE];
    private static final int[] PIXEL_BUF_320 = new int[U2_INPUT_SIZE * U2_INPUT_SIZE];
    private static final float[] INPUT_BUF_320 = new float[3 * U2_INPUT_SIZE * U2_INPUT_SIZE];

    public static final class AiQuadResult {
        public final PointF[] quad;      // Ordered [TL, TR, BR, BL] in [0..1]
        public final float confidence;   // Confidence score [0..1]
        public final String engineTag;   // "FastViT-SA24", "U2-Net", "FastViT-T8", "PointAI"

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

    public static Context getAppContext() {
        return appContext;
    }

    public static boolean isReady() {
        return sa24Session != null || t8Session != null || pointSession != null || u2netSession != null;
    }

    /**
     * Copies a bundled ONNX asset once to internal storage via streaming 64KB buffer
     * so ONNX Runtime loads the model directly from native disk memory without Java heap OOM.
     */
    private static File extractAssetToFile(Context ctx, String assetName) {
        try {
            File dir = new File(ctx.getFilesDir(), "camlab_ai_models");
            if (!dir.exists()) dir.mkdirs();
            File outFile = new File(dir, assetName);
            if (outFile.exists() && outFile.length() > 100_000L) {
                return outFile;
            }
            File tmp = new File(dir, assetName + ".tmp");
            try (InputStream is = ctx.getAssets().open(assetName);
                 FileOutputStream fos = new FileOutputStream(tmp)) {
                byte[] buf = new byte[65536];
                int n;
                while ((n = is.read(buf)) > 0) {
                    fos.write(buf, 0, n);
                }
            }
            if (outFile.exists()) outFile.delete();
            if (!tmp.renameTo(outFile)) return tmp;
            return outFile;
        } catch (Throwable t) {
            return null;
        }
    }

    private static OrtSession createSessionFromAsset(Context ctx, String assetName, int threads) {
        try {
            File modelFile = extractAssetToFile(ctx, assetName);
            if (modelFile == null || !modelFile.exists()) return null;
            OrtSession.SessionOptions opts = new OrtSession.SessionOptions();
            opts.setIntraOpNumThreads(threads);
            opts.setOptimizationLevel(OrtSession.SessionOptions.OptLevel.ALL_OPT);
            return ortEnv.createSession(modelFile.getAbsolutePath(), opts);
        } catch (Throwable t) {
            return null;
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
                // Stage 1: Instant live brains first (~100-300ms) so live camera locks immediately
                if (pointSession == null) {
                    pointSession = createSessionFromAsset(appContext, MODEL_POINT_ASSET, 2);
                }
                if (t8Session == null) {
                    t8Session = createSessionFromAsset(appContext, MODEL_T8_ASSET, 2);
                }
                // Stage 2: Flagship 83.1 MB Self-Attention Vision Transformer (highest accuracy!)
                if (sa24Session == null) {
                    sa24Session = createSessionFromAsset(appContext, MODEL_SA24_ASSET, 2);
                }
                // Stage 3: Full 176 MB U2-Net Deep Salient Document Segmentation Backup
                if (u2netSession == null) {
                    u2netSession = createSessionFromAsset(appContext, MODEL_U2NET_ASSET, 2);
                }
                initDone = true;
                return isReady();
            } catch (Throwable t) {
                initDone = true;
                return isReady();
            }
        }
    }

    public static AiQuadResult detectQuad(Bitmap frame) {
        return detectQuad(frame, false);
    }

    /**
     * Quad-Brain Neural Document Corner Detection:
     * - highAccuracy = false (live camera): FastViT-T8 -> PointAI -> FastViT-SA24 (real-time smooth)
     * - highAccuracy = true  (captured photo / import): FastViT-SA24 (83MB) -> U2-Net (176MB) -> FastViT-T8 -> PointAI
     */
    public static AiQuadResult detectQuad(Bitmap frame, boolean highAccuracy) {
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
                scaled = Bitmap.createScaledBitmap(frame, DOC_INPUT_SIZE, DOC_INPUT_SIZE, true);
                scaled.getPixels(PIXEL_BUF_256, 0, DOC_INPUT_SIZE, 0, 0, DOC_INPUT_SIZE, DOC_INPUT_SIZE);

                // DocAligner expects BGR float32 [0..1] CHW layout [1, 3, 256, 256]
                final int plane = DOC_INPUT_SIZE * DOC_INPUT_SIZE;
                final float inv255 = 1.0f / 255.0f;
                for (int i = 0; i < plane; i++) {
                    int px = PIXEL_BUF_256[i];
                    INPUT_BUF_256[i] = (px & 0xFF) * inv255;                     // B
                    INPUT_BUF_256[plane + i] = ((px >> 8) & 0xFF) * inv255;      // G
                    INPUT_BUF_256[plane * 2 + i] = ((px >> 16) & 0xFF) * inv255; // R
                }

                long[] inputShape = new long[]{1, 3, DOC_INPUT_SIZE, DOC_INPUT_SIZE};
                FloatBuffer fb = FloatBuffer.wrap(INPUT_BUF_256);
                AiQuadResult best = null;

                try (OnnxTensor inputTensor = OnnxTensor.createTensor(ortEnv, fb, inputShape)) {
                    if (highAccuracy) {
                        // Flagship 83.1 MB Self-Attention Vision Transformer first!
                        if (sa24Session != null) {
                            AiQuadResult r = runHeatmapSession(sa24Session, inputTensor, "FastViT-SA24");
                            if (r != null && r.confidence >= 0.36f) return r;
                            best = pickBetter(best, r);
                        }
                        if (t8Session != null) {
                            AiQuadResult r = runHeatmapSession(t8Session, inputTensor, "FastViT-T8");
                            if (r != null && r.confidence >= 0.45f) return r;
                            best = pickBetter(best, r);
                        }
                        if (pointSession != null) {
                            AiQuadResult r = runPointSession(pointSession, inputTensor);
                            best = pickBetter(best, r);
                        }
                    } else {
                        // Live camera: prioritize fast T8 + PointAI, fall back to SA24 if needed
                        if (t8Session != null) {
                            AiQuadResult r = runHeatmapSession(t8Session, inputTensor, "FastViT-T8");
                            if (r != null && r.confidence >= 0.38f) return r;
                            best = pickBetter(best, r);
                        }
                        if (pointSession != null) {
                            AiQuadResult r = runPointSession(pointSession, inputTensor);
                            if (r != null && r.confidence >= 0.52f) return r;
                            best = pickBetter(best, r);
                        }
                        if (best == null && sa24Session != null) {
                            AiQuadResult r = runHeatmapSession(sa24Session, inputTensor, "FastViT-SA24");
                            best = pickBetter(best, r);
                        }
                    }
                }

                // Brain #2 (176 MB U2-Net Deep Salient Segmentation) when corner models are unsure on still photos
                if (highAccuracy && (best == null || best.confidence < 0.36f) && u2netSession != null) {
                    AiQuadResult u2 = runU2NetSession(u2netSession, frame);
                    best = pickBetter(best, u2);
                }

                return best;
            } catch (Throwable t) {
                return null;
            } finally {
                if (scaled != null && scaled != frame) {
                    scaled.recycle();
                }
            }
        }
    }

    private static AiQuadResult pickBetter(AiQuadResult a, AiQuadResult b) {
        if (a == null) return b;
        if (b == null) return a;
        return b.confidence > a.confidence ? b : a;
    }

    private static AiQuadResult runHeatmapSession(OrtSession sess, OnnxTensor inputTensor, String tag) {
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
            return decodeHeatmaps(hm, hmW, hmH, tag);
        } catch (Throwable t) {
            return null;
        }
    }

    private static AiQuadResult runPointSession(OrtSession sess, OnnxTensor inputTensor) {
        try (OrtSession.Result res = sess.run(Collections.singletonMap("img", inputTensor))) {
            if (res.size() < 1) return null;
            float[] ptsArr;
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

            if (hasObj < MIN_POINT_OBJ_CONF || ptsArr.length < 8) return null;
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
     * Runs 176 MB U2-Net (RGB ImageNet-normalized [1, 3, 320, 320] -> [1, 1, 320, 320] saliency mask)
     * and extracts the true 4 perspective document corners from the largest salient foreground region.
     */
    private static AiQuadResult runU2NetSession(OrtSession sess, Bitmap frame) {
        Bitmap scaled = null;
        try {
            scaled = Bitmap.createScaledBitmap(frame, U2_INPUT_SIZE, U2_INPUT_SIZE, true);
            scaled.getPixels(PIXEL_BUF_320, 0, U2_INPUT_SIZE, 0, 0, U2_INPUT_SIZE, U2_INPUT_SIZE);

            final int plane = U2_INPUT_SIZE * U2_INPUT_SIZE;
            final float inv255 = 1.0f / 255.0f;
            for (int i = 0; i < plane; i++) {
                int px = PIXEL_BUF_320[i];
                float r = ((px >> 16) & 0xFF) * inv255;
                float g = ((px >> 8) & 0xFF) * inv255;
                float b = (px & 0xFF) * inv255;
                INPUT_BUF_320[i] = (r - 0.485f) / 0.229f;
                INPUT_BUF_320[plane + i] = (g - 0.456f) / 0.224f;
                INPUT_BUF_320[plane * 2 + i] = (b - 0.406f) / 0.225f;
            }

            String inName = sess.getInputNames().iterator().next();
            long[] shape = new long[]{1, 3, U2_INPUT_SIZE, U2_INPUT_SIZE};
            FloatBuffer fb = FloatBuffer.wrap(INPUT_BUF_320);
            try (OnnxTensor t = OnnxTensor.createTensor(ortEnv, fb, shape);
                 OrtSession.Result res = sess.run(Collections.singletonMap(inName, t))) {
                if (res.size() == 0) return null;
                OnnxTensor out = (OnnxTensor) res.get(0);
                long[] os = out.getInfo().getShape();
                if (os == null || os.length < 3) return null;
                int mh = (int) os[os.length - 2];
                int mw = (int) os[os.length - 1];
                int mPlane = mh * mw;
                FloatBuffer ob = out.getFloatBuffer();
                float[] mask = new float[Math.min(mPlane, ob.remaining())];
                ob.get(mask);

                float mn = Float.MAX_VALUE, mx = -Float.MAX_VALUE;
                for (float v : mask) {
                    if (v < mn) mn = v;
                    if (v > mx) mx = v;
                }
                float span = mx - mn;
                if (span < 1e-4f) return null;

                // Find largest foreground blob (norm >= 0.48) and extract its 4 perspective extreme corners
                boolean[] visited = new boolean[mPlane];
                int[] queue = new int[mPlane];
                int bestCount = 0;
                PointF[] bestPts = null;

                for (int idx = 0; idx < mPlane; idx++) {
                    if (visited[idx] || ((mask[idx] - mn) / span) < 0.48f) continue;
                    int qH = 0, qT = 0;
                    queue[qT++] = idx;
                    visited[idx] = true;
                    int cnt = 0;
                    int bTl = Integer.MAX_VALUE, bBr = Integer.MIN_VALUE;
                    int bTr = Integer.MIN_VALUE, bBl = Integer.MAX_VALUE;
                    PointF tl = new PointF(), tr = new PointF(), br = new PointF(), bl = new PointF();

                    while (qH < qT) {
                        int cur = queue[qH++];
                        int x = cur % mw, y = cur / mw;
                        cnt++;
                        int sum = x + y, diff = x - y;
                        if (sum < bTl) { bTl = sum; tl.set(x, y); }
                        if (sum > bBr) { bBr = sum; br.set(x, y); }
                        if (diff > bTr) { bTr = diff; tr.set(x, y); }
                        if (diff < bBl) { bBl = diff; bl.set(x, y); }

                        if (x > 0 && !visited[cur - 1] && ((mask[cur - 1] - mn) / span) >= 0.48f) { visited[cur - 1] = true; queue[qT++] = cur - 1; }
                        if (x < mw - 1 && !visited[cur + 1] && ((mask[cur + 1] - mn) / span) >= 0.48f) { visited[cur + 1] = true; queue[qT++] = cur + 1; }
                        if (y > 0 && !visited[cur - mw] && ((mask[cur - mw] - mn) / span) >= 0.48f) { visited[cur - mw] = true; queue[qT++] = cur - mw; }
                        if (y < mh - 1 && !visited[cur + mw] && ((mask[cur + mw] - mn) / span) >= 0.48f) { visited[cur + mw] = true; queue[qT++] = cur + mw; }
                    }
                    if (cnt > bestCount) {
                        bestCount = cnt;
                        bestPts = new PointF[]{
                                new PointF(Math.max(0.005f, Math.min(0.995f, tl.x / mw)), Math.max(0.005f, Math.min(0.995f, tl.y / mh))),
                                new PointF(Math.max(0.005f, Math.min(0.995f, tr.x / mw)), Math.max(0.005f, Math.min(0.995f, tr.y / mh))),
                                new PointF(Math.max(0.005f, Math.min(0.995f, br.x / mw)), Math.max(0.005f, Math.min(0.995f, br.y / mh))),
                                new PointF(Math.max(0.005f, Math.min(0.995f, bl.x / mw)), Math.max(0.005f, Math.min(0.995f, bl.y / mh)))
                        };
                    }
                }

                if (bestPts == null || bestCount < mPlane * 0.08) return null;
                PointF[] ordered = orderClockwise(bestPts);
                if (!isValidQuad(ordered)) return null;
                return new AiQuadResult(ordered, 0.58f, "U2-Net");
            }
        } catch (Throwable t) {
            return null;
        } finally {
            if (scaled != null && scaled != frame) scaled.recycle();
        }
    }

    private static AiQuadResult decodeHeatmaps(float[] hm, int hmW, int hmH, String tag) {
        int plane = hmW * hmH;
        if (plane <= 0 || hm.length < plane * 4) return null;

        PointF[] rawCorners = new PointF[4];
        float confSum = 0f;
        boolean[] visited = new boolean[plane];
        int[] queue = new int[plane];

        for (int ch = 0; ch < 4; ch++) {
            int base = ch * plane;
            float chMax = 0f;
            int peakIdx = -1;
            for (int idx = 0; idx < plane; idx++) {
                float v = hm[base + idx];
                if (v > chMax) { chMax = v; peakIdx = idx; }
            }
            if (peakIdx < 0 || chMax < MIN_CORNER_PEAK) return null;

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

                if (x > 0 && !visited[cur - 1] && hm[base + cur - 1] >= thr) { visited[cur - 1] = true; queue[qTail++] = cur - 1; }
                if (x < hmW - 1 && !visited[cur + 1] && hm[base + cur + 1] >= thr) { visited[cur + 1] = true; queue[qTail++] = cur + 1; }
                if (y > 0 && !visited[cur - hmW] && hm[base + cur - hmW] >= thr) { visited[cur - hmW] = true; queue[qTail++] = cur - hmW; }
                if (y < hmH - 1 && !visited[cur + hmW] && hm[base + cur + hmW] >= thr) { visited[cur + hmW] = true; queue[qTail++] = cur + hmW; }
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
        return new AiQuadResult(ordered, avgConf, tag);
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
