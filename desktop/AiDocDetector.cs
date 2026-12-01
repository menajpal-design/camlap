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
/// Offline Neural AI Document Corner Detector for camlab Desktop (Windows).
/// Runs embedded Apache-2.0 DocAligner LCNet-100 BiFPN ONNX (256x256 BGR -> 4-corner heatmaps)
/// completely locally via ONNX Runtime CPU.
/// </summary>
public static class AiDocDetector
{
    private const string ResourceName = "CamLabDesktop.doc_aligner_lcnet100.onnx";
    private const int InputSize = 256;
    private const float HeatmapThreshold = 0.30f;

    private static readonly object InitLock = new();
    private static readonly object InferLock = new();

    private static volatile InferenceSession? _session;
    private static volatile bool _initAttempted;
    private static volatile bool _ready;
    private static readonly float[] InputBuf = new float[3 * InputSize * InputSize];

    public sealed class AiQuadResult
    {
        public PointF[] Quad { get; }
        public float Confidence { get; }
        public AiQuadResult(PointF[] quad, float confidence)
        {
            Quad = quad;
            Confidence = confidence;
        }
    }

    public static bool IsReady => _ready && _session != null;

    public static void WarmUpAsync()
    {
        if (_ready || _initAttempted) return;
        Task.Run(EnsureLoaded);
    }

    public static bool EnsureLoaded()
    {
        if (_ready && _session != null) return true;
        lock (InitLock)
        {
            if (_ready && _session != null) return true;
            if (_initAttempted) return false;
            _initAttempted = true;
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using var stream = asm.GetManifestResourceStream(ResourceName);
                if (stream == null) return false;
                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                byte[] modelBytes = ms.ToArray();

                var opts = new SessionOptions
                {
                    IntraOpNumThreads = 2,
                    GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL
                };
                _session = new InferenceSession(modelBytes, opts);
                _ready = true;
                return true;
            }
            catch
            {
                _ready = false;
                _session = null;
                return false;
            }
        }
    }

    /// <summary>
    /// Detects normalized [TL, TR, BR, BL] document corners using the embedded ONNX neural model.
    /// Returns null if model unavailable or confidence/geometry check fails.
    /// </summary>
    public static AiQuadResult? DetectQuad(Bitmap src)
    {
        if (src == null) return null;
        if (!_ready && !_initAttempted)
        {
            EnsureLoaded();
        }
        if (!_ready || _session == null) return null;

        lock (InferLock)
        {
            if (!_ready || _session == null) return null;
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
                        InputBuf[idx] = bgra[off] * inv255;                // B
                        InputBuf[plane + idx] = bgra[off + 1] * inv255;    // G
                        InputBuf[plane * 2 + idx] = bgra[off + 2] * inv255;// R
                    }
                }

                var tensor = new DenseTensor<float>(InputBuf, new[] { 1, 3, InputSize, InputSize });
                var inputs = new List<NamedOnnxValue> { NamedOnnxValue.CreateFromTensor("img", tensor) };
                using var results = _session.Run(inputs);
                var first = results.FirstOrDefault();
                if (first == null) return null;

                var outTensor = first.AsTensor<float>();
                var dims = outTensor.Dimensions;
                if (dims.Length != 4 || dims[1] < 4) return null;

                int hmH = dims[2];
                int hmW = dims[3];
                float[] hm = outTensor is DenseTensor<float> dense
                    ? dense.Buffer.ToArray()
                    : outTensor.ToArray();

                return DecodeHeatmaps(hm, hmW, hmH);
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
            Array.Fill(visited, false);
            int baseOff = ch * plane;

            int bestSize = 0;
            float bestPeak = 0f;
            double bestCx = 0.0, bestCy = 0.0;

            for (int idx = 0; idx < plane; idx++)
            {
                if (hm[baseOff + idx] < HeatmapThreshold || visited[idx]) continue;

                int qHead = 0, qTail = 0;
                queue[qTail++] = idx;
                visited[idx] = true;

                int compSize = 0;
                float compPeak = 0f;
                double sumX = 0.0, sumY = 0.0, sumW = 0.0;

                while (qHead < qTail)
                {
                    int cur = queue[qHead++];
                    float val = hm[baseOff + cur];
                    int x = cur % hmW;
                    int y = cur / hmW;
                    compSize++;
                    if (val > compPeak) compPeak = val;
                    sumX += x * (double)val;
                    sumY += y * (double)val;
                    sumW += val;

                    if (x > 0 && !visited[cur - 1] && hm[baseOff + cur - 1] >= HeatmapThreshold)
                    {
                        visited[cur - 1] = true;
                        queue[qTail++] = cur - 1;
                    }
                    if (x < hmW - 1 && !visited[cur + 1] && hm[baseOff + cur + 1] >= HeatmapThreshold)
                    {
                        visited[cur + 1] = true;
                        queue[qTail++] = cur + 1;
                    }
                    if (y > 0 && !visited[cur - hmW] && hm[baseOff + cur - hmW] >= HeatmapThreshold)
                    {
                        visited[cur - hmW] = true;
                        queue[qTail++] = cur - hmW;
                    }
                    if (y < hmH - 1 && !visited[cur + hmW] && hm[baseOff + cur + hmW] >= HeatmapThreshold)
                    {
                        visited[cur + hmW] = true;
                        queue[qTail++] = cur + hmW;
                    }
                }

                if (compSize > bestSize || (compSize == bestSize && compPeak > bestPeak))
                {
                    bestSize = compSize;
                    bestPeak = compPeak;
                    bestCx = sumW > 1e-6 ? sumX / sumW : 0.0;
                    bestCy = sumW > 1e-6 ? sumY / sumW : 0.0;
                }
            }

            if (bestSize == 0 || bestPeak < HeatmapThreshold) return null;
            float nx = Math.Clamp((float)((bestCx + 0.5) / hmW), 0.005f, 0.995f);
            float ny = Math.Clamp((float)((bestCy + 0.5) / hmH), 0.005f, 0.995f);
            raw[ch] = new PointF(nx, ny);
            confSum += bestPeak;
        }

        var ordered = OrderClockwise(raw);
        if (!IsValidQuad(ordered)) return null;
        return new AiQuadResult(ordered, confSum * 0.25f);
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
        if (area < 0.06 || area > 0.99) return false;

        static double Dist(PointF a, PointF b) =>
            Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));

        double avgW = (Dist(q[0], q[1]) + Dist(q[3], q[2])) * 0.5;
        double avgH = (Dist(q[0], q[3]) + Dist(q[1], q[2])) * 0.5;
        if (avgW < 0.16 || avgH < 0.16) return false;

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
            if (ang < 36.0 || ang > 144.0) return false;
        }
        return true;
    }
}
