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
/// Dual-Brain Offline Neural AI Document Corner Detector for camlab Desktop (Windows).
/// Brain #1 (Primary): Apache-2.0 DocAligner FastViT-T8 BiFPN (13.2 MB Vision Transformer, 4-corner heatmaps)
/// Brain #2 (Fallback): Apache-2.0 DocAligner LCNet-050 Point Regressor (4.9 MB direct 4-corner + has_obj)
/// Embedded directly inside single-file camlab.exe — runs 100% locally via ONNX Runtime CPU.
/// </summary>
public static class AiDocDetector
{
    private const string HeatmapResource = "CamLabDesktop.doc_aligner_fastvit_t8.onnx";
    private const string PointResource = "CamLabDesktop.doc_aligner_point_lcnet050.onnx";
    private const int InputSize = 256;
    private const float MinCornerPeak = 0.18f;
    private const float MinAvgPeak = 0.28f;
    private const float MinPointObjConf = 0.45f;

    private static readonly object InitLock = new();
    private static readonly object InferLock = new();

    private static volatile InferenceSession? _heatmapSession;
    private static volatile InferenceSession? _pointSession;
    private static volatile bool _initStarted;
    private static volatile bool _initDone;
    private static readonly float[] InputBuf = new float[3 * InputSize * InputSize];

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

    public static bool IsReady => _heatmapSession != null || _pointSession != null;

    public static void WarmUpAsync()
    {
        if (_initDone || _initStarted) return;
        _initStarted = true;
        Task.Run(EnsureLoaded);
    }

    private static byte[]? LoadResourceBytes(string resourceName)
    {
        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream(resourceName);
        if (stream == null) return null;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    public static bool EnsureLoaded()
    {
        if (_initDone && IsReady) return true;
        lock (InitLock)
        {
            if (_initDone && IsReady) return true;
            try
            {
                if (_pointSession == null)
                {
                    try
                    {
                        byte[]? ptBytes = LoadResourceBytes(PointResource);
                        if (ptBytes != null)
                        {
                            var opts = new SessionOptions
                            {
                                IntraOpNumThreads = 2,
                                GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL
                            };
                            _pointSession = new InferenceSession(ptBytes, opts);
                        }
                    }
                    catch { _pointSession = null; }
                }

                if (_heatmapSession == null)
                {
                    try
                    {
                        byte[]? hmBytes = LoadResourceBytes(HeatmapResource);
                        if (hmBytes != null)
                        {
                            var opts = new SessionOptions
                            {
                                IntraOpNumThreads = 2,
                                GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL
                            };
                            _heatmapSession = new InferenceSession(hmBytes, opts);
                        }
                    }
                    catch { _heatmapSession = null; }
                }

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
                using var resized = new Bitmap(InputSize, InputSize, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(resized))
                {
                    g.InterpolationMode = InterpolationMode.Bilinear;
                    g.DrawImage(src, 0, 0, InputSize, InputSize);
                }

                var rect = new Rectangle(0, 0, InputSize, InputSize);
                var bd = resized.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                byte[] bgra = new byte[Math.Abs(bd.Stride) * InputSize];
                int stride = bd.Stride;
                try
                {
                    Marshal.Copy(bd.Scan0, bgra, 0, bgra.Length);
                }
                finally
                {
                    resized.UnlockBits(bd);
                }

                // DocAligner expects BGR float32 [0..1] CHW layout [1, 3, 256, 256]
                const int plane = InputSize * InputSize;
                const float inv255 = 1f / 255f;
                for (int y = 0; y < InputSize; y++)
                {
                    int rowOff = y * stride;
                    int pRow = y * InputSize;
                    for (int x = 0; x < InputSize; x++)
                    {
                        int off = rowOff + x * 4;
                        int idx = pRow + x;
                        InputBuf[idx] = bgra[off] * inv255;                 // B
                        InputBuf[plane + idx] = bgra[off + 1] * inv255;     // G
                        InputBuf[plane * 2 + idx] = bgra[off + 2] * inv255; // R
                    }
                }

                var tensor = new DenseTensor<float>(InputBuf, new[] { 1, 3, InputSize, InputSize });
                var inputs = new List<NamedOnnxValue> { NamedOnnxValue.CreateFromTensor("img", tensor) };

                // Brain #1: FastViT-T8 Vision Transformer Heatmap
                AiQuadResult? hmRes = null;
                if (_heatmapSession != null)
                {
                    try
                    {
                        using var res = _heatmapSession.Run(inputs);
                        var first = res.FirstOrDefault();
                        if (first != null)
                        {
                            var outT = first.AsTensor<float>();
                            var dims = outT.Dimensions;
                            if (dims.Length == 4 && dims[1] >= 4)
                            {
                                float[] hm = outT is DenseTensor<float> d ? d.Buffer.ToArray() : outT.ToArray();
                                hmRes = DecodeHeatmaps(hm, dims[3], dims[2]);
                            }
                        }
                    }
                    catch { hmRes = null; }
                }

                if (hmRes != null && hmRes.Confidence >= 0.40f)
                {
                    return hmRes;
                }

                // Brain #2: LCNet-050 Direct Point Regressor
                AiQuadResult? ptRes = null;
                if (_pointSession != null)
                {
                    try
                    {
                        using var res = _pointSession.Run(inputs);
                        var ptVal = res.FirstOrDefault(v => v.Name == "points") ?? res.FirstOrDefault();
                        var objVal = res.FirstOrDefault(v => v.Name == "has_obj") ?? (res.Count >= 2 ? res.ElementAt(1) : null);
                        float hasObj = 1.0f;
                        if (objVal != null)
                        {
                            var ot = objVal.AsTensor<float>();
                            var oa = ot is DenseTensor<float> d ? d.Buffer.ToArray() : ot.ToArray();
                            if (oa.Length >= 1) hasObj = oa[0];
                        }
                        if (hasObj >= MinPointObjConf && ptVal != null)
                        {
                            var pt = ptVal.AsTensor<float>();
                            var pa = pt is DenseTensor<float> d ? d.Buffer.ToArray() : pt.ToArray();
                            if (pa.Length >= 8)
                            {
                                var raw = new PointF[4];
                                for (int i = 0; i < 4; i++)
                                {
                                    raw[i] = new PointF(
                                        Math.Clamp(pa[i * 2], 0.005f, 0.995f),
                                        Math.Clamp(pa[i * 2 + 1], 0.005f, 0.995f));
                                }
                                var ordered = OrderClockwise(raw);
                                if (IsValidQuad(ordered))
                                {
                                    ptRes = new AiQuadResult(ordered, hasObj, "PointAI");
                                }
                            }
                        }
                    }
                    catch { ptRes = null; }
                }

                if (hmRes != null && ptRes != null)
                    return hmRes.Confidence >= ptRes.Confidence * 0.85f ? hmRes : ptRes;
                return hmRes ?? ptRes;
            }
            catch
            {
                return null;
            }
        }
    }

    private static AiQuadResult? DecodeHeatmaps(float[] hm, int hmW, int hmH)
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
                int x = cur % hmW;
                int y = cur / hmW;
                sumX += x * (double)val;
                sumY += y * (double)val;
                sumW += val;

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
        return new AiQuadResult(ordered, avgConf, "FastViT");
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
