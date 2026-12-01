using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace CamLabDesktop;

/// <summary>
/// Quad-Brain Offline Neural AI Document Detector for camlab Desktop (Windows — 277 MB Local AI Brain):
///   Brain #1 (83.1 MB):  Apache-2.0 DocAligner FastViT-SA24 BiFPN (Flagship 24-layer Self-Attention Transformer)
///   Brain #2 (176.0 MB): Apache-2.0 U2-Net Deep Salient Document Segmentation (320x320 mask -> 4 corners)
///   Brain #3 (13.2 MB):  Apache-2.0 DocAligner FastViT-T8 BiFPN
///   Brain #4 (4.9 MB):   Apache-2.0 DocAligner LCNet-050 Point Regressor
/// Streams embedded resources once to %LocalAppData%\camlab\ai_models\ so ONNX Runtime loads directly from disk.
/// </summary>
public static class AiDocDetector
{
    private const string Sa24Resource = "CamLabDesktop.doc_aligner_fastvit_sa24.onnx";
    private const string U2NetResource = "CamLabDesktop.u2net.onnx";
    private const string T8Resource = "CamLabDesktop.doc_aligner_fastvit_t8.onnx";
    private const string PointResource = "CamLabDesktop.doc_aligner_point_lcnet050.onnx";

    private const int DocInputSize = 256;
    private const int U2InputSize = 320;
    private const float MinCornerPeak = 0.18f;
    private const float MinAvgPeak = 0.28f;
    private const float MinPointObjConf = 0.45f;

    private static readonly object InitLock = new();
    private static readonly object InferLock = new();

    private static volatile InferenceSession? _sa24Session;
    private static volatile InferenceSession? _u2netSession;
    private static volatile InferenceSession? _t8Session;
    private static volatile InferenceSession? _pointSession;
    private static volatile bool _initStarted;
    private static volatile bool _initDone;
    private static readonly float[] InputBuf256 = new float[3 * DocInputSize * DocInputSize];
    private static readonly float[] InputBuf320 = new float[3 * U2InputSize * U2InputSize];

    public sealed class AiQuadResult
    {
        public PointF[] Quad { get; }
        public float Confidence { get; }
        public string EngineTag { get; }
        public AiQuadResult(PointF[] quad, float confidence, string engineTag)
        {
            Quad = quad;
            Confidence = confidence;
            EngineTag = engineTag;
        }
    }

    public static bool IsReady => _sa24Session != null || _t8Session != null || _pointSession != null || _u2netSession != null;

    public static void WarmUpAsync()
    {
        if (_initDone || _initStarted) return;
        _initStarted = true;
        Task.Run(EnsureLoaded);
    }

    private static string? ExtractEmbeddedToCache(string resourceName, string fileName)
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            using var stream = asm.GetManifestResourceStream(resourceName);
            if (stream == null) return null;

            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "camlab", "ai_models");
            Directory.CreateDirectory(dir);
            string outPath = Path.Combine(dir, fileName);

            if (File.Exists(outPath) && new FileInfo(outPath).Length == stream.Length)
                return outPath;

            string tmp = outPath + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
            {
                stream.CopyTo(fs);
            }
            if (File.Exists(outPath)) File.Delete(outPath);
            File.Move(tmp, outPath);
            return outPath;
        }
        catch
        {
            return null;
        }
    }

    private static InferenceSession? CreateSession(string resourceName, string fileName)
    {
        try
        {
            string? path = ExtractEmbeddedToCache(resourceName, fileName);
            if (path == null || !File.Exists(path)) return null;
            var opts = new SessionOptions
            {
                IntraOpNumThreads = 2,
                GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL
            };
            return new InferenceSession(path, opts);
        }
        catch
        {
            return null;
        }
    }

    public static bool EnsureLoaded()
    {
        if (_initDone && IsReady) return true;
        lock (InitLock)
        {
            if (_initDone && IsReady) return true;
            try
            {
                _sa24Session ??= CreateSession(Sa24Resource, "doc_aligner_fastvit_sa24.onnx");
                _t8Session ??= CreateSession(T8Resource, "doc_aligner_fastvit_t8.onnx");
                _pointSession ??= CreateSession(PointResource, "doc_aligner_point_lcnet050.onnx");
                _u2netSession ??= CreateSession(U2NetResource, "u2net.onnx");
                _initDone = true;
                return IsReady;
            }
            catch
            {
                _initDone = true;
                return IsReady;
            }
        }
    }

    public static AiQuadResult? DetectQuad(Bitmap src)
    {
        if (src == null) return null;
        if (!IsReady && !_initDone)
        {
            EnsureLoaded();
        }
        if (!IsReady) return null;

        lock (InferLock)
        {
            if (!IsReady) return null;
            try
            {
                using var resized = new Bitmap(DocInputSize, DocInputSize, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(resized))
                {
                    g.InterpolationMode = InterpolationMode.Bilinear;
                    g.DrawImage(src, 0, 0, DocInputSize, DocInputSize);
                }

                var rect = new Rectangle(0, 0, DocInputSize, DocInputSize);
                var bd = resized.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                byte[] bgra = new byte[Math.Abs(bd.Stride) * DocInputSize];
                int stride = bd.Stride;
                try { Marshal.Copy(bd.Scan0, bgra, 0, bgra.Length); }
                finally { resized.UnlockBits(bd); }

                const int plane = DocInputSize * DocInputSize;
                const float inv255 = 1f / 255f;
                for (int y = 0; y < DocInputSize; y++)
                {
                    int rowOff = y * stride, pRow = y * DocInputSize;
                    for (int x = 0; x < DocInputSize; x++)
                    {
                        int off = rowOff + x * 4, idx = pRow + x;
                        InputBuf256[idx] = bgra[off] * inv255;                 // B
                        InputBuf256[plane + idx] = bgra[off + 1] * inv255;     // G
                        InputBuf256[plane * 2 + idx] = bgra[off + 2] * inv255; // R
                    }
                }

                var tensor = new DenseTensor<float>(InputBuf256, new[] { 1, 3, DocInputSize, DocInputSize });
                var inputs = new List<NamedOnnxValue> { NamedOnnxValue.CreateFromTensor("img", tensor) };

                AiQuadResult? best = null;
                static AiQuadResult? Pick(AiQuadResult? a, AiQuadResult? b) =>
                    a == null ? b : (b == null ? a : (b.Confidence > a.Confidence ? b : a));

                // Brain #1: 83.1 MB Flagship FastViT-SA24 Vision Transformer
                if (_sa24Session != null)
                {
                    var r = RunHeatmap(_sa24Session, inputs, "FastViT-SA24");
                    if (r != null && r.Confidence >= 0.36f) return r;
                    best = Pick(best, r);
                }

                // Brain #3: FastViT-T8
                if (_t8Session != null)
                {
                    var r = RunHeatmap(_t8Session, inputs, "FastViT-T8");
                    if (r != null && r.Confidence >= 0.45f) return r;
                    best = Pick(best, r);
                }

                // Brain #4: LCNet-050 Direct Point Regressor
                if (_pointSession != null)
                {
                    best = Pick(best, RunPoint(_pointSession, inputs));
                }

                // Brain #2: 176 MB U2-Net Deep Salient Document Segmentation Backup
                if ((best == null || best.Confidence < 0.36f) && _u2netSession != null)
                {
                    best = Pick(best, RunU2Net(_u2netSession, src));
                }

                return best;
            }
            catch
            {
                return null;
            }
        }
    }

    private static AiQuadResult? RunHeatmap(InferenceSession sess, List<NamedOnnxValue> inputs, string tag)
    {
        try
        {
            using var res = sess.Run(inputs);
            var first = res.FirstOrDefault();
            if (first == null) return null;
            var outT = first.AsTensor<float>();
            var dims = outT.Dimensions;
            if (dims.Length != 4 || dims[1] < 4) return null;
            float[] hm = outT is DenseTensor<float> d ? d.Buffer.ToArray() : outT.ToArray();
            return DecodeHeatmaps(hm, dims[3], dims[2], tag);
        }
        catch { return null; }
    }

    private static AiQuadResult? RunPoint(InferenceSession sess, List<NamedOnnxValue> inputs)
    {
        try
        {
            using var res = sess.Run(inputs);
            var ptVal = res.FirstOrDefault(v => v.Name == "points") ?? res.FirstOrDefault();
            var objVal = res.FirstOrDefault(v => v.Name == "has_obj") ?? (res.Count >= 2 ? res.ElementAt(1) : null);
            float hasObj = 1.0f;
            if (objVal != null)
            {
                var ot = objVal.AsTensor<float>();
                var oa = ot is DenseTensor<float> d ? d.Buffer.ToArray() : ot.ToArray();
                if (oa.Length >= 1) hasObj = oa[0];
            }
            if (hasObj < MinPointObjConf || ptVal == null) return null;
            var pt = ptVal.AsTensor<float>();
            var pa = pt is DenseTensor<float> pd ? pd.Buffer.ToArray() : pt.ToArray();
            if (pa.Length < 8) return null;
            var raw = new PointF[4];
            for (int i = 0; i < 4; i++)
            {
                raw[i] = new PointF(Math.Clamp(pa[i * 2], 0.005f, 0.995f), Math.Clamp(pa[i * 2 + 1], 0.005f, 0.995f));
            }
            var ordered = OrderClockwise(raw);
            return IsValidQuad(ordered) ? new AiQuadResult(ordered, hasObj, "PointAI") : null;
        }
        catch { return null; }
    }

    private static AiQuadResult? RunU2Net(InferenceSession sess, Bitmap src)
    {
        try
        {
            using var resized = new Bitmap(U2InputSize, U2InputSize, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(resized))
            {
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.DrawImage(src, 0, 0, U2InputSize, U2InputSize);
            }
            var rect = new Rectangle(0, 0, U2InputSize, U2InputSize);
            var bd = resized.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            byte[] bgra = new byte[Math.Abs(bd.Stride) * U2InputSize];
            int stride = bd.Stride;
            try { Marshal.Copy(bd.Scan0, bgra, 0, bgra.Length); }
            finally { resized.UnlockBits(bd); }

            const int plane = U2InputSize * U2InputSize;
            const float inv255 = 1f / 255f;
            for (int y = 0; y < U2InputSize; y++)
            {
                int rowOff = y * stride, pRow = y * U2InputSize;
                for (int x = 0; x < U2InputSize; x++)
                {
                    int off = rowOff + x * 4, idx = pRow + x;
                    float r = bgra[off + 2] * inv255, g = bgra[off + 1] * inv255, b = bgra[off] * inv255;
                    InputBuf320[idx] = (r - 0.485f) / 0.229f;
                    InputBuf320[plane + idx] = (g - 0.456f) / 0.224f;
                    InputBuf320[plane * 2 + idx] = (b - 0.406f) / 0.225f;
                }
            }

            string inName = sess.InputMetadata.Keys.First();
            var t = new DenseTensor<float>(InputBuf320, new[] { 1, 3, U2InputSize, U2InputSize });
            using var res = sess.Run(new[] { NamedOnnxValue.CreateFromTensor(inName, t) });
            var first = res.FirstOrDefault();
            if (first == null) return null;
            var outT = first.AsTensor<float>();
            var dims = outT.Dimensions;
            if (dims.Length < 3) return null;
            int mh = dims[dims.Length - 2], mw = dims[dims.Length - 1];
            int mPlane = mh * mw;
            float[] mask = outT is DenseTensor<float> d ? d.Buffer.ToArray() : outT.ToArray();
            if (mask.Length < mPlane) return null;

            float mn = float.MaxValue, mx = float.MinValue;
            for (int i = 0; i < mPlane; i++) { if (mask[i] < mn) mn = mask[i]; if (mask[i] > mx) mx = mask[i]; }
            float span = mx - mn;
            if (span < 1e-4f) return null;

            var visited = new bool[mPlane];
            var queue = new int[mPlane];
            int bestCount = 0;
            PointF[]? bestPts = null;
            for (int idx = 0; idx < mPlane; idx++)
            {
                if (visited[idx] || ((mask[idx] - mn) / span) < 0.48f) continue;
                int qH = 0, qT = 0;
                queue[qT++] = idx; visited[idx] = true;
                int cnt = 0, bTl = int.MaxValue, bBr = int.MinValue, bTr = int.MinValue, bBl = int.MaxValue;
                PointF tl = default, tr = default, br = default, bl = default;
                while (qH < qT)
                {
                    int cur = queue[qH++];
                    int x = cur % mw, y = cur / mw;
                    cnt++;
                    int s = x + y, df = x - y;
                    if (s < bTl) { bTl = s; tl = new PointF(x, y); }
                    if (s > bBr) { bBr = s; br = new PointF(x, y); }
                    if (df > bTr) { bTr = df; tr = new PointF(x, y); }
                    if (df < bBl) { bBl = df; bl = new PointF(x, y); }
                    if (x > 0 && !visited[cur - 1] && ((mask[cur - 1] - mn) / span) >= 0.48f) { visited[cur - 1] = true; queue[qT++] = cur - 1; }
                    if (x < mw - 1 && !visited[cur + 1] && ((mask[cur + 1] - mn) / span) >= 0.48f) { visited[cur + 1] = true; queue[qT++] = cur + 1; }
                    if (y > 0 && !visited[cur - mw] && ((mask[cur - mw] - mn) / span) >= 0.48f) { visited[cur - mw] = true; queue[qT++] = cur - mw; }
                    if (y < mh - 1 && !visited[cur + mw] && ((mask[cur + mw] - mn) / span) >= 0.48f) { visited[cur + mw] = true; queue[qT++] = cur + mw; }
                }
                if (cnt > bestCount)
                {
                    bestCount = cnt;
                    bestPts = new[]
                    {
                        new PointF(Math.Clamp(tl.X / mw, 0.005f, 0.995f), Math.Clamp(tl.Y / mh, 0.005f, 0.995f)),
                        new PointF(Math.Clamp(tr.X / mw, 0.005f, 0.995f), Math.Clamp(tr.Y / mh, 0.005f, 0.995f)),
                        new PointF(Math.Clamp(br.X / mw, 0.005f, 0.995f), Math.Clamp(br.Y / mh, 0.005f, 0.995f)),
                        new PointF(Math.Clamp(bl.X / mw, 0.005f, 0.995f), Math.Clamp(bl.Y / mh, 0.005f, 0.995f))
                    };
                }
            }
            if (bestPts == null || bestCount < mPlane * 0.08) return null;
            var ordered = OrderClockwise(bestPts);
            return IsValidQuad(ordered) ? new AiQuadResult(ordered, 0.58f, "U2-Net") : null;
        }
        catch { return null; }
    }

    private static AiQuadResult? DecodeHeatmaps(float[] hm, int hmW, int hmH, string tag)
    {
        int plane = hmW * hmH;
        if (plane <= 0 || hm.Length < plane * 4) return null;

        var raw = new PointF[4];
        float confSum = 0f;
        var visited = new bool[plane];
        var queue = new int[plane];

        for (int ch = 0; ch < 4; ch++)
        {
            int baseOff = ch * plane;
            float chMax = 0f;
            int peakIdx = -1;
            for (int idx = 0; idx < plane; idx++)
            {
                float v = hm[baseOff + idx];
                if (v > chMax) { chMax = v; peakIdx = idx; }
            }
            if (peakIdx < 0 || chMax < MinCornerPeak) return null;

            float thr = Math.Max(MinCornerPeak, chMax * 0.45f);
            Array.Fill(visited, false);
            int qHead = 0, qTail = 0;
            queue[qTail++] = peakIdx;
            visited[peakIdx] = true;

            double sumX = 0.0, sumY = 0.0, sumW = 0.0;
            while (qHead < qTail)
            {
                int cur = queue[qHead++];
                float val = hm[baseOff + cur];
                int x = cur % hmW, y = cur / hmW;
                sumX += x * (double)val; sumY += y * (double)val; sumW += val;
                if (x > 0 && !visited[cur - 1] && hm[baseOff + cur - 1] >= thr) { visited[cur - 1] = true; queue[qTail++] = cur - 1; }
                if (x < hmW - 1 && !visited[cur + 1] && hm[baseOff + cur + 1] >= thr) { visited[cur + 1] = true; queue[qTail++] = cur + 1; }
                if (y > 0 && !visited[cur - hmW] && hm[baseOff + cur - hmW] >= thr) { visited[cur - hmW] = true; queue[qTail++] = cur - hmW; }
                if (y < hmH - 1 && !visited[cur + hmW] && hm[baseOff + cur + hmW] >= thr) { visited[cur + hmW] = true; queue[qTail++] = cur + hmW; }
            }

            double cx = sumW > 1e-6 ? sumX / sumW : (peakIdx % hmW);
            double cy = sumW > 1e-6 ? sumY / sumW : (peakIdx / hmW);
            raw[ch] = new PointF(
                Math.Clamp((float)((cx + 0.5) / hmW), 0.005f, 0.995f),
                Math.Clamp((float)((cy + 0.5) / hmH), 0.005f, 0.995f));
            confSum += chMax;
        }

        float avgConf = confSum * 0.25f;
        if (avgConf < MinAvgPeak) return null;

        var ordered = OrderClockwise(raw);
        if (!IsValidQuad(ordered)) return null;
        return new AiQuadResult(ordered, avgConf, tag);
    }

    private static PointF[] OrderClockwise(PointF[] pts)
    {
        var bySum = pts.OrderBy(p => p.X + p.Y).ToArray();
        var byDiff = pts.OrderBy(p => p.Y - p.X).ToArray();
        return new[] { bySum[0], byDiff[0], bySum[3], byDiff[3] };
    }

    private static bool IsValidQuad(PointF[] q)
    {
        double area = 0.0;
        for (int i = 0; i < 4; i++)
        {
            var p1 = q[i];
            var p2 = q[(i + 1) % 4];
            area += p1.X * p2.Y - p2.X * p1.Y;
        }
        area = Math.Abs(area) * 0.5;
        if (area < 0.04 || area > 0.995) return false;

        static double Dist(PointF a, PointF b) =>
            Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));

        double avgW = (Dist(q[0], q[1]) + Dist(q[3], q[2])) * 0.5;
        double avgH = (Dist(q[0], q[3]) + Dist(q[1], q[2])) * 0.5;
        if (avgW < 0.14 || avgH < 0.14) return false;

        for (int i = 0; i < 4; i++)
        {
            var prev = q[(i + 3) % 4];
            var cur = q[i];
            var next = q[(i + 1) % 4];
            double ax = prev.X - cur.X, ay = prev.Y - cur.Y;
            double bx = next.X - cur.X, by = next.Y - cur.Y;
            double la = Math.Sqrt(ax * ax + ay * ay);
            double lb = Math.Sqrt(bx * bx + by * by);
            if (la < 1e-3 || lb < 1e-3) return false;
            double cos = Math.Clamp((ax * bx + ay * by) / (la * lb), -1.0, 1.0);
            double ang = Math.Acos(cos) * (180.0 / Math.PI);
            if (ang < 30.0 || ang > 150.0) return false;
        }
        return true;
    }
}
