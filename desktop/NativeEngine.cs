using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;

namespace CamLabDesktop;

public sealed class PortraitAnalysis
{
    public bool FaceDetected { get; set; }
    public double Confidence { get; set; }
    public float CenterX { get; set; }
    public float CrownY { get; set; }
    public float ChinY { get; set; }
    public float FaceWidth { get; set; }
    public bool IsFemale { get; set; }
    public string GenderLabel => IsFemale ? "মেয়ে / নারী (Female)" : "ছেলে / পুরুষ (Male)";
    public string AttireLabel { get; set; } = "পোশাক বিশ্লেষণ সম্পন্ন";
    public bool NeedsFormalSuit { get; set; }
}

public static class NativeEngine
{
    public static Bitmap LoadBitmapOriented(string path, int maxDim = 1800)
    {
        using var fs = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read);
        using var img = Image.FromStream(fs);
        var bmp = new Bitmap(img);

        try
        {
            if (img.PropertyIdList.Contains(0x0112))
            {
                var prop = img.GetPropertyItem(0x0112);
                if (prop?.Value != null && prop.Value.Length >= 2)
                {
                    ushort val = BitConverter.ToUInt16(prop.Value, 0);
                    RotateFlipType rft = val switch
                    {
                        3 => RotateFlipType.Rotate180FlipNone,
                        6 => RotateFlipType.Rotate90FlipNone,
                        8 => RotateFlipType.Rotate270FlipNone,
                        _ => RotateFlipType.RotateNoneFlipNone
                    };
                    if (rft != RotateFlipType.RotateNoneFlipNone) bmp.RotateFlip(rft);
                }
            }
        }
        catch { }

        if (Math.Max(bmp.Width, bmp.Height) > maxDim)
        {
            double s = (double)maxDim / Math.Max(bmp.Width, bmp.Height);
            int nw = Math.Max(1, (int)Math.Round(bmp.Width * s));
            int nh = Math.Max(1, (int)Math.Round(bmp.Height * s));
            var resized = new Bitmap(nw, nh, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(resized);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(bmp, 0, 0, nw, nh);
            bmp.Dispose();
            return resized;
        }
        return bmp;
    }

    public static PortraitAnalysis AnalyzePortrait(Bitmap src)
    {
        var res = new PortraitAnalysis();
        int maxW = 280;
        double scale = Math.Min(1.0, (double)maxW / Math.Max(src.Width, src.Height));
        int w = Math.Max(60, (int)Math.Round(src.Width * scale));
        int h = Math.Max(60, (int)Math.Round(src.Height * scale));

        using var small = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(small))
        {
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.DrawImage(src, 0, 0, w, h);
        }

        byte[] buf = ExtractBgraBytes(small, out int stride);
        bool[] skin = new bool[w * h];
        byte[] lum = new byte[w * h];

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int off = y * stride + x * 4;
                byte b = buf[off], g = buf[off + 1], r = buf[off + 2];
                int idx = y * w + x;
                lum[idx] = (byte)((299 * r + 587 * g + 114 * b) / 1000);

                double cb = 128 - 0.168736 * r - 0.331264 * g + 0.5 * b;
                double cr = 128 + 0.5 * r - 0.418688 * g - 0.081312 * b;
                bool isYCbCrSkin = cb >= 77 && cb <= 130 && cr >= 132 && cr <= 176 && r > 50;
                bool isRgbSkin = r > 75 && g > 35 && b > 20 && (r - b) > 12 && r >= g;
                skin[idx] = isYCbCrSkin || isRgbSkin;
            }
        }

        // Background color sample
        int bgOff = 2 * stride + 2 * 4;
        byte bgB = buf[bgOff], bgG = buf[bgOff + 1], bgR = buf[bgOff + 2];

        double bestScore = 0;
        int bestX = (int)(w * 0.32), bestY = (int)(h * 0.16), bestW = (int)(w * 0.36), bestH = (int)(h * 0.44);
        int minS = Math.Max(22, (int)(Math.Min(w, h) * 0.18));
        int maxS = (int)(Math.Min(w, h) * 0.70);

        for (int size = minS; size <= maxS; size += Math.Max(6, size / 5))
        {
            int bw = (int)(size * 0.85);
            int bh = (int)(size * 1.12);
            if (bw >= w || bh >= h) continue;
            int step = Math.Max(5, size / 6);

            for (int y = (int)(h * 0.02); y <= (int)(h * 0.74) - bh; y += step)
            {
                for (int x = (int)(w * 0.08); x <= (int)(w * 0.92) - bw; x += step)
                {
                    int skinHits = 0, darkFeat = 0, tot = 0;
                    int inc = Math.Max(2, bw / 14);
                    for (int py = y; py < y + bh; py += inc)
                    {
                        for (int px = x; px < x + bw; px += inc)
                        {
                            int idx = py * w + px;
                            tot++;
                            if (skin[idx]) skinHits++;
                            double relY = (double)(py - y) / bh;
                            if (relY > 0.22 && relY < 0.55 && lum[idx] < 95) darkFeat++;
                        }
                    }

                    double skinRatio = (double)skinHits / Math.Max(1, tot);
                    double featRatio = (double)darkFeat / Math.Max(1, tot);
                    if (skinRatio < 0.28 || skinRatio > 0.95 || featRatio < 0.02) continue;

                    double centerDist = Math.Abs((x + bw * 0.5) - w * 0.5) / w;
                    double score = (skinRatio * 1.4 + Math.Min(0.25, featRatio * 2.2)) * Math.Sqrt(bw * bh) * (1 - centerDist * 0.35);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestX = x; bestY = y; bestW = bw; bestH = bh;
                        res.FaceDetected = true;
                    }
                }
            }
        }

        // Hair crown above forehead
        int scanX1 = Math.Max(0, bestX + (int)(bestW * 0.25));
        int scanX2 = Math.Min(w - 1, bestX + (int)(bestW * 0.75));
        int crown = Math.Max(0, bestY - (int)(bestH * 0.14));
        for (int y = bestY; y >= Math.Max(0, bestY - (int)(bestH * 0.42)); y--)
        {
            int fg = 0, tot = 0;
            for (int x = scanX1; x <= scanX2; x += 2)
            {
                int off = y * stride + x * 4;
                double d = Math.Sqrt(Math.Pow(buf[off + 2] - bgR, 2) + Math.Pow(buf[off + 1] - bgG, 2) + Math.Pow(buf[off] - bgB, 2));
                tot++;
                if (d > 28) fg++;
            }
            if (tot > 0 && (double)fg / tot > 0.28) crown = y;
        }
        int chin = Math.Min(h - 1, bestY + bestH);

        // Gender estimation: side hair volume + jaw darkness
        int sideHair = 0, sideTot = 0;
        for (int y = bestY + (int)(bestH * 0.45); y <= Math.Min(h - 1, chin + (int)(bestH * 0.30)); y += 2)
        {
            for (int x = Math.Max(0, bestX - (int)(bestW * 0.32)); x < Math.Max(0, bestX - 2); x += 2)
            {
                sideTot++;
                int off = y * stride + x * 4;
                double d = Math.Sqrt(Math.Pow(buf[off + 2] - bgR, 2) + Math.Pow(buf[off + 1] - bgG, 2) + Math.Pow(buf[off] - bgB, 2));
                if (d > 30 && !skin[y * w + x] && lum[y * w + x] < 125) sideHair++;
            }
            for (int x = Math.Min(w - 1, bestX + bestW + 2); x < Math.Min(w - 1, bestX + bestW + (int)(bestW * 0.32)); x += 2)
            {
                sideTot++;
                int off = y * stride + x * 4;
                double d = Math.Sqrt(Math.Pow(buf[off + 2] - bgR, 2) + Math.Pow(buf[off + 1] - bgG, 2) + Math.Pow(buf[off] - bgB, 2));
                if (d > 30 && !skin[y * w + x] && lum[y * w + x] < 125) sideHair++;
            }
        }
        double sideRatio = (double)sideHair / Math.Max(1, sideTot);
        res.IsFemale = sideRatio > 0.28;

        // Attire analysis below chin
        int cY1 = Math.Min(h - 2, chin + (int)(bestH * 0.20));
        int cY2 = Math.Min(h - 1, chin + (int)(bestH * 0.72));
        int darkChest = 0, brightChest = 0, cTot = 0;
        for (int y = cY1; y <= cY2; y += 2)
        {
            for (int x = Math.Max(0, bestX - (int)(bestW * 0.3)); x <= Math.Min(w - 1, bestX + (int)(bestW * 1.3)); x += 2)
            {
                int l = lum[y * w + x];
                cTot++;
                if (l < 75) darkChest++;
                else if (l > 185) brightChest++;
            }
        }
        if (darkChest > cTot * 0.45)
        {
            res.AttireLabel = "ফরমাল স্যুট / ডার্ক পোশাক ✓";
            res.NeedsFormalSuit = false;
        }
        else if (brightChest > cTot * 0.52)
        {
            res.AttireLabel = "ফরমাল সাদা/হালকা শার্ট ✓";
            res.NeedsFormalSuit = false;
        }
        else
        {
            res.AttireLabel = "সাধারণ পোশাক (ফরমাল স্যুট দিন)";
            res.NeedsFormalSuit = true;
        }

        double inv = 1.0 / scale;
        res.CenterX = (float)((bestX + bestW * 0.5) * inv);
        res.CrownY = (float)(crown * inv);
        res.ChinY = (float)(chin * inv);
        res.FaceWidth = (float)(bestW * inv);
        res.Confidence = res.FaceDetected ? 92 : 60;
        return res;
    }

    /// <summary>
    /// Proper GrabCut-style Multi-Cluster Foreground/Background Cutout with Spatial Portrait Prior,
    /// MRF edge-aware relaxation & outer border cleanup. Returns ARGB Bitmap with transparent background.
    /// </summary>
    public static Bitmap ExtractForegroundCutout(Bitmap src, PortraitAnalysis? info = null)
    {
        int w = src.Width, h = src.Height;
        int workMax = 280;
        float sc = Math.Min(1f, (float)workMax / Math.Max(w, h));
        int gw = Math.Max(48, (int)Math.Round(w * sc));
        int gh = Math.Max(48, (int)Math.Round(h * sc));

        using var smallBmp = new Bitmap(gw, gh, PixelFormat.Format32bppArgb);
        using (var gs = Graphics.FromImage(smallBmp))
        {
            gs.InterpolationMode = InterpolationMode.HighQualityBilinear;
            gs.DrawImage(src, 0, 0, gw, gh);
        }
        byte[] gbuf = ExtractBgraBytes(smallBmp, out int gStride);

        float fCx = (info != null ? info.CenterX : w * 0.5f) * sc;
        float fW = Math.Max(14f, (info != null ? info.FaceWidth : w * 0.36f) * sc);
        float fTop = (info != null ? info.CrownY : h * 0.14f) * sc;
        float fChin = (info != null ? info.ChinY : h * 0.60f) * sc;
        float fCy = (fTop + fChin) * 0.50f;
        float fRx = Math.Max(10f, fW * 0.38f);
        float fRy = Math.Max(14f, (fChin - fTop) * 0.45f);

        // Collect Foreground samples (Face + Neck + Upper Torso center) and Background samples (outer perimeter)
        var fgSamples = new List<(float B, float G, float R)>();
        var bgSamples = new List<(float B, float G, float R)>();

        for (int y = 0; y < gh; y += 2)
        {
            for (int x = 0; x < gw; x += 2)
            {
                int off = y * gStride + x * 4;
                float pb = gbuf[off], pg = gbuf[off + 1], pr = gbuf[off + 2];
                float nx = (x - fCx) / fRx, ny = (y - fCy) / fRy;
                bool inFace = (nx * nx + ny * ny) < 0.72f;
                bool inTorso = (y > fChin && y < gh * 0.96f && Math.Abs(x - fCx) < fW * 0.42f);
                bool inOuter = (x < gw * 0.08f || x > gw * 0.92f || (y < Math.Max(8f, fTop * 0.65f) && Math.Abs(x - fCx) > fW * 0.65f));

                if (inFace || inTorso)
                {
                    if ((x + y) % 4 == 0) fgSamples.Add((pb, pg, pr));
                }
                else if (inOuter)
                {
                    bgSamples.Add((pb, pg, pr));
                }
            }
        }
        if (fgSamples.Count == 0) fgSamples.Add((128, 128, 128));
        if (bgSamples.Count == 0) bgSamples.Add((240, 240, 240));

        // Initial likelihood probability map + spatial body prior
        float[] prob = new float[gw * gh];
        for (int y = 0; y < gh; y++)
        {
            for (int x = 0; x < gw; x++)
            {
                int idx = y * gw + x;
                int off = y * gStride + x * 4;
                float pb = gbuf[off], pg = gbuf[off + 1], pr = gbuf[off + 2];

                float nx = (x - fCx) / (fRx * 1.15f), ny = (y - fCy) / (fRy * 1.15f);
                if (nx * nx + ny * ny < 0.75f || (y > fChin && Math.Abs(x - fCx) < fW * 0.40f))
                {
                    prob[idx] = 1.0f;
                    continue;
                }
                if (x < gw * 0.02f || x > gw * 0.98f || y < Math.Max(4f, fTop * 0.35f))
                {
                    prob[idx] = 0.0f;
                    continue;
                }

                double minBg = double.MaxValue;
                foreach (var sw in bgSamples)
                {
                    double db = pb - sw.B, dg = pg - sw.G, dr = pr - sw.R;
                    double d2 = db * db * 0.8 + dg * dg * 1.2 + dr * dr * 1.0;
                    if (d2 < minBg) minBg = d2;
                }

                double minFg = double.MaxValue;
                int stepFg = Math.Max(1, fgSamples.Count / 40);
                for (int k = 0; k < fgSamples.Count; k += stepFg)
                {
                    var sw = fgSamples[k];
                    double db = pb - sw.B, dg = pg - sw.G, dr = pr - sw.R;
                    double d2 = db * db * 0.8 + dg * dg * 1.2 + dr * dr * 1.0;
                    if (d2 < minFg) minFg = d2;
                }

                double dBg = Math.Sqrt(minBg);
                double dFg = Math.Sqrt(minFg);
                float colorLik = (float)(dBg / (dBg + dFg + 1e-4));

                // Shoulder/body geometric prior silhouette
                float bodySpan = (y < fTop) ? 0.1f : (y < fChin ? fW * 0.65f : fW * (0.75f + (y - fChin) / Math.Max(20f, gh - fChin) * 0.75f));
                float dx = Math.Abs(x - fCx);
                float spatialPrior = dx <= bodySpan ? 0.68f : (dx <= bodySpan * 1.35f ? 0.42f : 0.18f);

                prob[idx] = Math.Clamp(colorLik * 0.68f + spatialPrior * 0.32f, 0f, 1f);
            }
        }

        // 4 iterations of edge-aware MRF smoothness (keeps sharp contours, removes speckles)
        float[] nextProb = new float[gw * gh];
        for (int iter = 0; iter < 4; iter++)
        {
            for (int y = 1; y < gh - 1; y++)
            {
                for (int x = 1; x < gw - 1; x++)
                {
                    int idx = y * gw + x;
                    float nx = (x - fCx) / fRx, ny = (y - fCy) / fRy;
                    if (nx * nx + ny * ny < 0.72f || (y > fChin && Math.Abs(x - fCx) < fW * 0.40f))
                    {
                        nextProb[idx] = 1.0f;
                        continue;
                    }
                    int off = y * gStride + x * 4;
                    float cB = gbuf[off], cG = gbuf[off + 1], cR = gbuf[off + 2];

                    float wSum = 1.2f, pSum = prob[idx] * 1.2f;
                    int[] nb = { idx - 1, idx + 1, idx - gw, idx + gw };
                    foreach (int ni in nb)
                    {
                        int nyi = ni / gw, nxi = ni % gw;
                        int noff = nyi * gStride + nxi * 4;
                        float colDiff = Math.Abs(cB - gbuf[noff]) + Math.Abs(cG - gbuf[noff + 1]) + Math.Abs(cR - gbuf[noff + 2]);
                        float edgeW = (float)Math.Exp(-colDiff / 45f);
                        wSum += edgeW;
                        pSum += prob[ni] * edgeW;
                    }
                    nextProb[idx] = Math.Clamp(pSum / wSum, 0f, 1f);
                }
            }
            Array.Copy(nextProb, prob, prob.Length);
        }

        // Border-connected Flood Cleanup so enclosed light clothing isn't punched
        bool[] bgVisited = new bool[gw * gh];
        var flood = new Queue<int>();
        for (int x = 0; x < gw; x++) { flood.Enqueue(x); bgVisited[x] = true; }
        for (int y = 1; y < gh; y++)
        {
            int l = y * gw, r = y * gw + gw - 1;
            flood.Enqueue(l); bgVisited[l] = true;
            flood.Enqueue(r); bgVisited[r] = true;
        }
        bool[] isBg = new bool[gw * gh];
        while (flood.Count > 0)
        {
            int idx = flood.Dequeue();
            if (prob[idx] > 0.56f) continue;
            isBg[idx] = true;
            int x = idx % gw, y = idx / gw;
            if (x + 1 < gw && !bgVisited[idx + 1]) { bgVisited[idx + 1] = true; flood.Enqueue(idx + 1); }
            if (x - 1 >= 0 && !bgVisited[idx - 1]) { bgVisited[idx - 1] = true; flood.Enqueue(idx - 1); }
            if (y + 1 < gh && !bgVisited[idx + gw]) { bgVisited[idx + gw] = true; flood.Enqueue(idx + gw); }
            if (y - 1 >= 0 && !bgVisited[idx - gw]) { bgVisited[idx - gw] = true; flood.Enqueue(idx - gw); }
        }

        var fullBmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var gf = Graphics.FromImage(fullBmp)) gf.DrawImage(src, 0, 0, w, h);
        byte[] fbuf = ExtractBgraBytes(fullBmp, out int fStride);

        for (int y = 0; y < h; y++)
        {
            float fy = ((y + 0.5f) * gh / h) - 0.5f;
            int y0 = Math.Clamp((int)Math.Floor(fy), 0, gh - 1);
            int y1 = Math.Clamp(y0 + 1, 0, gh - 1);
            float wy = Math.Max(0f, fy - y0);
            for (int x = 0; x < w; x++)
            {
                float fx = ((x + 0.5f) * gw / w) - 0.5f;
                int x0 = Math.Clamp((int)Math.Floor(fx), 0, gw - 1);
                int x1 = Math.Clamp(x0 + 1, 0, gw - 1);
                float wx = Math.Max(0f, fx - x0);

                float a00 = isBg[y0 * gw + x0] ? 0f : (prob[y0 * gw + x0] > 0.50f ? 1f : 0f);
                float a10 = isBg[y0 * gw + x1] ? 0f : (prob[y0 * gw + x1] > 0.50f ? 1f : 0f);
                float a01 = isBg[y1 * gw + x0] ? 0f : (prob[y1 * gw + x0] > 0.50f ? 1f : 0f);
                float a11 = isBg[y1 * gw + x1] ? 0f : (prob[y1 * gw + x1] > 0.50f ? 1f : 0f);
                float a = (a00 * (1f - wx) + a10 * wx) * (1f - wy) + (a01 * (1f - wx) + a11 * wx) * wy;

                int off = y * fStride + x * 4;
                fbuf[off + 3] = (byte)Math.Clamp(Math.Round(a * 255f), 0, 255);
            }
        }
        WriteBgraBytes(fullBmp, fbuf);
        return fullBmp;
    }

    public static Bitmap ReplaceBackground(Bitmap src, Color bgColor, int tolerance = 38, PortraitAnalysis? info = null)
    {
        using var cut = ExtractForegroundCutout(src, info);
        var outBmp = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(outBmp);
        g.Clear(bgColor);
        g.DrawImage(cut, 0, 0, src.Width, src.Height);
        return outBmp;
    }

    public static Bitmap RenderPassportPhoto(
        Bitmap src,
        PortraitAnalysis info,
        int targetW,
        int targetH,
        float userZoom,
        float panX,
        float panY,
        int suitMode,
        Color bgColor,
        bool doReplaceBg,
        Bitmap? precomputedCutout = null)
    {
        Bitmap? tempCut = null;
        Bitmap working = doReplaceBg
            ? (precomputedCutout ?? (tempCut = ExtractForegroundCutout(src, info)))
            : src;
        try
        {
            var outBmp = new Bitmap(targetW, targetH, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(outBmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.Clear(doReplaceBg ? bgColor : working.GetPixel(Math.Min(working.Width - 1, 4), Math.Min(working.Height - 1, 4)));

            float headH = Math.Max(40f, info.ChinY - info.CrownY);
            float headRatio = targetW > targetH ? 0.58f : 0.54f;
            float fitScale = (targetH * headRatio) / headH;
            float minCoverW = (float)targetW / working.Width;
            float baseScale = doReplaceBg ? Math.Max(fitScale, minCoverW * 0.72f) : Math.Max(fitScale, minCoverW);
            float finalScale = baseScale * userZoom;

            float offX = (targetW * 0.5f) - (info.CenterX * finalScale) + panX;
            float offY = (targetH * (targetW > targetH ? 0.08f : 0.11f)) - (info.CrownY * finalScale) + panY;

            g.DrawImage(working, offX, offY, working.Width * finalScale, working.Height * finalScale);

            if (suitMode > 0)
            {
                float renderedChinY = (info.ChinY * finalScale) + offY;
                float neckY = Math.Clamp(renderedChinY + targetH * 0.045f, targetH * 0.58f, targetH * 0.78f);
                DrawFormalSuit(g, targetW, targetH, neckY, suitMode);
            }

            return outBmp;
        }
        finally
        {
            tempCut?.Dispose();
        }
    }

    private static void DrawFormalSuit(Graphics g, int w, int h, float neckY, int suitMode)
    {
        Color suitCol = suitMode switch
        {
            2 => Color.FromArgb(30, 58, 138),   // Navy
            3 => Color.FromArgb(31, 41, 55),    // Women's dark blazer
            _ => Color.FromArgb(17, 24, 39)     // Men's black suit
        };
        Color tieCol = suitMode == 2 ? Color.FromArgb(185, 28, 28) : Color.FromArgb(153, 27, 27);

        float cx = w * 0.5f;
        float collarHalf = w * 0.16f;
        float shoulderW = w * 0.52f;
        float dropY = h * 1.05f;

        using var shirtPath = new GraphicsPath();
        shirtPath.AddPolygon(new[] {
            new PointF(cx - collarHalf * 0.9f, neckY),
            new PointF(cx + collarHalf * 0.9f, neckY),
            new PointF(cx + collarHalf * 1.3f, dropY),
            new PointF(cx - collarHalf * 1.3f, dropY)
        });
        using (var whiteBrush = new SolidBrush(Color.White))
            g.FillPath(whiteBrush, shirtPath);

        if (suitMode == 1 || suitMode == 2)
        {
            using var tiePath = new GraphicsPath();
            tiePath.AddPolygon(new[] {
                new PointF(cx - w * 0.032f, neckY + h * 0.02f),
                new PointF(cx + w * 0.032f, neckY + h * 0.02f),
                new PointF(cx + w * 0.048f, dropY),
                new PointF(cx - w * 0.048f, dropY)
            });
            using var tieBrush = new SolidBrush(tieCol);
            g.FillPath(tieBrush, tiePath);
        }

        using var suitBrush = new SolidBrush(suitCol);
        using var leftJacket = new GraphicsPath();
        leftJacket.AddLines(new[] {
            new PointF(cx - collarHalf, neckY - h * 0.01f),
            new PointF(cx - shoulderW * 0.85f, neckY + h * 0.06f),
            new PointF(-w * 0.05f, h * 0.88f),
            new PointF(-w * 0.05f, dropY),
            new PointF(cx - (suitMode == 3 ? w * 0.08f : w * 0.02f), dropY)
        });
        leftJacket.CloseFigure();
        g.FillPath(suitBrush, leftJacket);

        using var rightJacket = new GraphicsPath();
        rightJacket.AddLines(new[] {
            new PointF(cx + collarHalf, neckY - h * 0.01f),
            new PointF(cx + shoulderW * 0.85f, neckY + h * 0.06f),
            new PointF(w * 1.05f, h * 0.88f),
            new PointF(w * 1.05f, dropY),
            new PointF(cx + (suitMode == 3 ? w * 0.08f : w * 0.02f), dropY)
        });
        rightJacket.CloseFigure();
        g.FillPath(suitBrush, rightJacket);

        using var lapelPen = new Pen(Color.FromArgb(11, 15, 25), Math.Max(2f, w * 0.008f));
        g.DrawLine(lapelPen, cx - collarHalf, neckY, cx - w * 0.03f, h * 0.94f);
        g.DrawLine(lapelPen, cx + collarHalf, neckY, cx + w * 0.03f, h * 0.94f);
    }

    public static Bitmap ComposePrintSheet(
        Bitmap singlePhoto,
        float photoMmW,
        float photoMmH,
        string paperSize,
        int photosPerRow,
        int rowsWanted,
        bool cutLines,
        bool hasBorder)
    {
        float sheetMmW = 210f, sheetMmH = 297f;
        if (paperSize == "4x6") { sheetMmW = 152.4f; sheetMmH = 101.6f; }
        else if (paperSize == "5x7") { sheetMmW = 177.8f; sheetMmH = 127f; }
        return ComposePrintSheet(singlePhoto, photoMmW, photoMmH, sheetMmW, sheetMmH, photosPerRow, rowsWanted, cutLines, hasBorder);
    }

    public static Bitmap ComposePrintSheet(
        Bitmap singlePhoto,
        float photoMmW,
        float photoMmH,
        float sheetMmW,
        float sheetMmH,
        int photosPerRow,
        int rowsWanted,
        bool cutLines,
        bool hasBorder,
        bool tileLandscapeOnSheet = false)
    {
        const int dpi = 240;
        sheetMmW = Math.Clamp(sheetMmW, 40f, 600f);
        sheetMmH = Math.Clamp(sheetMmH, 40f, 600f);

        Bitmap? rotatedTile = null;
        Bitmap tileBmp = singlePhoto;
        float effPhotoMmW = photoMmW, effPhotoMmH = photoMmH;
        if (tileLandscapeOnSheet)
        {
            rotatedTile = new Bitmap(singlePhoto);
            rotatedTile.RotateFlip(RotateFlipType.Rotate90FlipNone);
            tileBmp = rotatedTile;
            effPhotoMmW = photoMmH;
            effPhotoMmH = photoMmW;
        }

        int sheetW = (int)Math.Round((sheetMmW / 25.4f) * dpi);
        int sheetH = (int)Math.Round((sheetMmH / 25.4f) * dpi);

        var sheet = new Bitmap(sheetW, sheetH, PixelFormat.Format32bppArgb);
        try
        {
            using var g = Graphics.FromImage(sheet);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.Clear(Color.White);

            float photoW = (effPhotoMmW / 25.4f) * dpi;
            float photoH = (effPhotoMmH / 25.4f) * dpi;
            float gap = (3.5f / 25.4f) * dpi;
            float margin = (6f / 25.4f) * dpi;

            int cols = Math.Max(1, photosPerRow);
            float usableW = sheetW - margin * 2f;
            float reqW = cols * photoW + (cols - 1) * gap;
            if (reqW > usableW)
            {
                float shrink = usableW / reqW;
                photoW *= shrink;
                photoH *= shrink;
                gap = Math.Max(8f, gap * shrink);
            }

            int maxRows = Math.Max(1, (int)Math.Floor((sheetH - margin * 2f + gap) / (photoH + gap)));
            int rows = rowsWanted <= 0 ? maxRows : Math.Min(maxRows, rowsWanted);

            float gridW = cols * photoW + (cols - 1) * gap;
            float startX = (sheetW - gridW) * 0.5f;
            float startY = margin + dpi * 0.08f;

            using var borderPen = new Pen(Color.FromArgb(203, 213, 225), 2f);
            using var cutPen = new Pen(Color.FromArgb(148, 163, 184), 1.5f) { DashStyle = DashStyle.Dash };

            int total = 0;
            for (int r = 0; r < rows; r++)
            {
                float py = startY + r * (photoH + gap);
                if (py + photoH > sheetH - margin) break;
                for (int c = 0; c < cols; c++)
                {
                    float px = startX + c * (photoW + gap);
                    g.DrawImage(tileBmp, px, py, photoW, photoH);
                    if (hasBorder) g.DrawRectangle(borderPen, px, py, photoW, photoH);
                    if (cutLines)
                    {
                        float mLen = Math.Min(22f, gap * 0.5f);
                        g.DrawLine(cutPen, px - mLen, py, px, py);
                        g.DrawLine(cutPen, px, py - mLen, px, py);
                        g.DrawLine(cutPen, px + photoW, py, px + photoW + mLen, py);
                        g.DrawLine(cutPen, px + photoW, py - mLen, px + photoW, py);
                    }
                    total++;
                }
            }

            using var f = new Font("Segoe UI", Math.Max(10, dpi * 0.036f), FontStyle.Bold);
            using var b = new SolidBrush(Color.FromArgb(100, 116, 139));
            g.DrawString($"camlab Desktop Print Studio | {Math.Round(sheetMmW)}x{Math.Round(sheetMmH)}mm | {cols} Photos/Row • {total} Total • {dpi} DPI", f, b, margin, sheetH - dpi * 0.16f);

            return sheet;
        }
        finally
        {
            rotatedTile?.Dispose();
        }
    }

    public static Bitmap ApplyDocFilter(Bitmap src, int mode)
    {
        return ApplyDocFilterWithAdjust(src, mode, 0, 0);
    }

    /// <summary>
    /// camlab Pro Shadow & Uneven Lighting Removal via Downscaled Illumination Division.
    /// Estimates smooth paper lighting (max-sampled dilation + box blur) and divides each channel
    /// so shadows disappear and paper becomes clean white while text & stamps stay crisp.
    /// </summary>
    public static Bitmap RemoveDocumentShadows(Bitmap src, float strength = 0.88f)
    {
        int w = src.Width, h = src.Height;
        if (w < 16 || h < 16) return new Bitmap(src);

        using var src32 = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var gs = Graphics.FromImage(src32)) gs.DrawImage(src, 0, 0, w, h);
        byte[] buf = ExtractBgraBytes(src32, out int stride);

        float sc = Math.Min(1f, 140f / Math.Max(w, h));
        int sw = Math.Max(16, (int)Math.Round(w * sc));
        int sh = Math.Max(16, (int)Math.Round(h * sc));
        float[] bgB = new float[sw * sh];
        float[] bgG = new float[sw * sh];
        float[] bgR = new float[sw * sh];

        for (int sy = 0; sy < sh; sy++)
        {
            int y0 = (sy * h) / sh;
            int y1 = Math.Min(h - 1, ((sy + 1) * h) / sh);
            int stepY = Math.Max(1, (y1 - y0) / 3);
            for (int sx = 0; sx < sw; sx++)
            {
                int x0 = (sx * w) / sw;
                int x1 = Math.Min(w - 1, ((sx + 1) * w) / sw);
                int stepX = Math.Max(1, (x1 - x0) / 3);
                byte mb = 0, mg = 0, mr = 0;
                for (int y = y0; y <= y1; y += stepY)
                {
                    int row = y * stride;
                    for (int x = x0; x <= x1; x += stepX)
                    {
                        int off = row + x * 4;
                        if (buf[off] > mb) mb = buf[off];
                        if (buf[off + 1] > mg) mg = buf[off + 1];
                        if (buf[off + 2] > mr) mr = buf[off + 2];
                    }
                }
                int idx = sy * sw + sx;
                bgB[idx] = mb; bgG[idx] = mg; bgR[idx] = mr;
            }
        }

        static void DilateAndBlur(float[] ch, int cw, int chH)
        {
            float[] t1 = new float[cw * chH];
            float[] t2 = new float[cw * chH];
            for (int y = 0; y < chH; y++)
            {
                int row = y * cw;
                for (int x = 0; x < cw; x++)
                {
                    float m = 0f;
                    int x0 = Math.Max(0, x - 4), x1 = Math.Min(cw - 1, x + 4);
                    for (int k = x0; k <= x1; k++) if (ch[row + k] > m) m = ch[row + k];
                    t1[row + x] = m;
                }
            }
            for (int y = 0; y < chH; y++)
            {
                int y0 = Math.Max(0, y - 4), y1 = Math.Min(chH - 1, y + 4);
                for (int x = 0; x < cw; x++)
                {
                    float m = 0f;
                    for (int k = y0; k <= y1; k++) if (t1[k * cw + x] > m) m = t1[k * cw + x];
                    t2[y * cw + x] = m;
                }
            }
            for (int y = 0; y < chH; y++)
            {
                int row = y * cw;
                for (int x = 0; x < cw; x++)
                {
                    float sum = 0f; int cnt = 0;
                    int x0 = Math.Max(0, x - 6), x1 = Math.Min(cw - 1, x + 6);
                    for (int k = x0; k <= x1; k++) { sum += t2[row + k]; cnt++; }
                    t1[row + x] = sum / cnt;
                }
            }
            for (int y = 0; y < chH; y++)
            {
                int y0 = Math.Max(0, y - 6), y1 = Math.Min(chH - 1, y + 6);
                for (int x = 0; x < cw; x++)
                {
                    float sum = 0f; int cnt = 0;
                    for (int k = y0; k <= y1; k++) { sum += t1[k * cw + x]; cnt++; }
                    ch[y * cw + x] = Math.Max(42f, sum / cnt);
                }
            }
        }

        DilateAndBlur(bgB, sw, sh);
        DilateAndBlur(bgG, sw, sh);
        DilateAndBlur(bgR, sw, sh);

        float invStr = 1f - strength;
        for (int y = 0; y < h; y++)
        {
            float fy = (float)y * (sh - 1) / Math.Max(1, h - 1);
            int y0 = (int)Math.Floor(fy);
            int y1 = Math.Min(sh - 1, y0 + 1);
            float wy = fy - y0;
            int row0 = y0 * sw, row1 = y1 * sw;
            int dstRow = y * stride;
            for (int x = 0; x < w; x++)
            {
                float fx = (float)x * (sw - 1) / Math.Max(1, w - 1);
                int x0 = (int)Math.Floor(fx);
                int x1 = Math.Min(sw - 1, x0 + 1);
                float wx = fx - x0;

                float w00 = (1f - wx) * (1f - wy), w10 = wx * (1f - wy), w01 = (1f - wx) * wy, w11 = wx * wy;
                int i00 = row0 + x0, i10 = row0 + x1, i01 = row1 + x0, i11 = row1 + x1;
                float bb = bgB[i00] * w00 + bgB[i10] * w10 + bgB[i01] * w01 + bgB[i11] * w11;
                float bg = bgG[i00] * w00 + bgG[i10] * w10 + bgG[i01] * w01 + bgG[i11] * w11;
                float br = bgR[i00] * w00 + bgR[i10] * w10 + bgR[i01] * w01 + bgR[i11] * w11;

                int off = dstRow + x * 4;
                float nb = Math.Min(255f, (buf[off] / bb) * 255f);
                float ng = Math.Min(255f, (buf[off + 1] / bg) * 255f);
                float nr = Math.Min(255f, (buf[off + 2] / br) * 255f);

                buf[off] = (byte)Math.Clamp((int)Math.Round(nb * strength + buf[off] * invStr), 0, 255);
                buf[off + 1] = (byte)Math.Clamp((int)Math.Round(ng * strength + buf[off + 1] * invStr), 0, 255);
                buf[off + 2] = (byte)Math.Clamp((int)Math.Round(nr * strength + buf[off + 2] * invStr), 0, 255);
            }
        }

        var outBmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        WriteBgraBytes(outBmp, buf);
        return outBmp;
    }

    /// <summary>
    /// Applies one of 7 document filters with optional brightness and contrast.
    /// Modes: 0=Original, 1=Auto, 2=Magic Color, 3=Gray, 4=B&W, 5=B&W2, 6=Soft White.
    /// </summary>
    public static Bitmap ApplyDocFilterWithAdjust(Bitmap src, int mode, int brightnessDelta, int contrastDelta) =>
        mode is 2 or 6
            ? DocumentWhiteningBitmap.Apply(src, soft: mode == 6, brightnessDelta, contrastDelta)
            : ApplyLegacyDocFilter(src, mode, brightnessDelta, contrastDelta);

    // IDs are photographic documents; keep their previous color treatment and do not bleach the portrait.
    internal static Bitmap EnhanceIdCardColor(Bitmap src) => ApplyLegacyDocFilter(src, 2, 0, 0);

    private static Bitmap ApplyLegacyDocFilter(Bitmap src, int mode, int brightnessDelta, int contrastDelta)
    {
        if (mode == 0 && brightnessDelta == 0 && contrastDelta == 0)
            return new Bitmap(src);

        Bitmap? shadowClean = mode switch
        {
            1 => RemoveDocumentShadows(src, 0.72f),
            2 => RemoveDocumentShadows(src, 0.92f),
            3 => RemoveDocumentShadows(src, 0.65f),
            4 => RemoveDocumentShadows(src, 0.90f),
            5 => RemoveDocumentShadows(src, 0.94f),
            _ => null
        };
        Bitmap workSrc = shadowClean ?? src;
        try
        {
        var outBmp = new Bitmap(workSrc.Width, workSrc.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(outBmp);
        using var ia = new ImageAttributes();

        float baseContrast = mode switch
        {
            1 => 1.18f, // Auto
            2 => 1.28f, // Magic Color
            3 => 1.14f, // Gray
            4 => 1.75f, // B&W
            5 => 2.25f, // B&W 2
            _ => 1.00f  // Original
        };
        float baseBright = mode switch
        {
            1 => 0.03f,
            2 => 0.02f,
            3 => 0.02f,
            4 => 0.02f,
            5 => 0.04f,
            _ => 0.00f
        };

        float contrast = Math.Clamp(baseContrast * (1f + contrastDelta / 100f), 0.35f, 3.2f);
        float brightOffset = baseBright + (brightnessDelta / 120f);
        float t = (-0.5f * contrast + 0.5f) + brightOffset;

        bool isMono = mode == 3 || mode == 4 || mode == 5;
        ColorMatrix cm;
        if (isMono)
        {
            cm = new ColorMatrix(new[]
            {
                new[] { 0.30f * contrast, 0.30f * contrast, 0.30f * contrast, 0f, 0f },
                new[] { 0.59f * contrast, 0.59f * contrast, 0.59f * contrast, 0f, 0f },
                new[] { 0.11f * contrast, 0.11f * contrast, 0.11f * contrast, 0f, 0f },
                new[] { 0f, 0f, 0f, 1f, 0f },
                new[] { t, t, t, 0f, 1f }
            });
        }
        else if (mode == 2)
        {
            // Magic Color: gentle saturation boost + crisp contrast on shadow-free paper
            float s = 1.24f;
            float sr = (1f - s) * 0.30f;
            float sg = (1f - s) * 0.59f;
            float sb = (1f - s) * 0.11f;
            cm = new ColorMatrix(new[]
            {
                new[] { (sr + s) * contrast, sr * contrast, sr * contrast, 0f, 0f },
                new[] { sg * contrast, (sg + s) * contrast, sg * contrast, 0f, 0f },
                new[] { sb * contrast, sb * contrast, (sb + s) * contrast, 0f, 0f },
                new[] { 0f, 0f, 0f, 1f, 0f },
                new[] { t, t, t, 0f, 1f }
            });
        }
        else
        {
            cm = new ColorMatrix(new[]
            {
                new[] { contrast, 0f, 0f, 0f, 0f },
                new[] { 0f, contrast, 0f, 0f, 0f },
                new[] { 0f, 0f, contrast, 0f, 0f },
                new[] { 0f, 0f, 0f, 1f, 0f },
                new[] { t, t, t, 0f, 1f }
            });
        }

        ia.SetColorMatrix(cm);
        g.DrawImage(workSrc, new Rectangle(0, 0, workSrc.Width, workSrc.Height), 0, 0, workSrc.Width, workSrc.Height, GraphicsUnit.Pixel, ia);
        return outBmp;
        }
        finally
        {
            shadowClean?.Dispose();
        }
    }

    /// <summary>
    /// camlab Pro Multi-Candidate Document Quad Detector in pure C#:
    /// Uses Multi-Channel (Dilated Gray + Chroma/Saturation) Sobel Edge Fusion + 3 Independent Generators:
    ///   1) Clean-Paper-Seeded RGB FloodFill (tol=24/72, 36/105) with True 4-Corner Perspective Extremes
    ///   2) Robust 4-Border Median Line Fitting & Perspective Intersection (handles shadows/skew)
    ///   3) Border-Background Contrast Connected Component (handles colored cards/certificates)
    /// Scores all candidates by 4-side edge support, inside/outside contrast, corner angles & area.
    /// </summary>
    public static PointF[] DetectDocumentQuad(Bitmap src)
    {
        PointF[] DefaultQuad() => new[]
        {
            new PointF(0.05f, 0.05f),
            new PointF(0.95f, 0.05f),
            new PointF(0.95f, 0.95f),
            new PointF(0.05f, 0.95f)
        };

        int w = src.Width, h = src.Height;
        if (w < 60 || h < 60) return DefaultQuad();

        // Stage 0 (Primary): Offline Quad-Brain Neural AI + Sub-Pixel Corner Snapping
        var aiRes = AiDocDetector.DetectQuad(src);
        if (aiRes != null && aiRes.Confidence >= 0.36f)
        {
            return RefineQuadSubPixel(src, aiRes.Quad);
        }

        int sw = Math.Min(280, w);
        int sh = Math.Max(48, (int)Math.Round(h * ((double)sw / w)));
        using var small = new Bitmap(sw, sh, PixelFormat.Format32bppArgb);
        using (var gs = Graphics.FromImage(small))
        {
            gs.InterpolationMode = InterpolationMode.Bilinear;
            gs.DrawImage(src, 0, 0, sw, sh);
        }

        byte[] buf = ExtractBgraBytes(small, out int stride);
        int nPx = sw * sh;
        byte[] gray = new byte[nPx];
        byte[] chroma = new byte[nPx];
        for (int y = 0; y < sh; y++)
        {
            int row = y * stride;
            int gRow = y * sw;
            for (int x = 0; x < sw; x++)
            {
                int off = row + x * 4;
                byte b = buf[off], g = buf[off + 1], r = buf[off + 2];
                gray[gRow + x] = (byte)((77 * r + 150 * g + 29 * b) >> 8);
                byte mx = Math.Max(r, Math.Max(g, b));
                byte mn = Math.Min(r, Math.Min(g, b));
                chroma[gRow + x] = (byte)(mx - mn);
            }
        }

        // Separable 5x5 morphological dilation to erase interior dark printed text
        byte[] dilTmp = new byte[nPx];
        byte[] dilated = new byte[nPx];
        for (int y = 0; y < sh; y++)
        {
            int row = y * sw;
            for (int x = 0; x < sw; x++)
            {
                byte m = 0;
                int x0 = Math.Max(0, x - 2), x1 = Math.Min(sw - 1, x + 2);
                for (int k = x0; k <= x1; k++) if (gray[row + k] > m) m = gray[row + k];
                dilTmp[row + x] = m;
            }
        }
        for (int y = 0; y < sh; y++)
        {
            int y0 = Math.Max(0, y - 2), y1 = Math.Min(sh - 1, y + 2);
            for (int x = 0; x < sw; x++)
            {
                byte m = 0;
                for (int k = y0; k <= y1; k++) if (dilTmp[k * sw + x] > m) m = dilTmp[k * sw + x];
                dilated[y * sw + x] = m;
            }
        }

        // Multi-channel edge map (Dilated Gray + Chroma + Raw Gray)
        byte[] edges = new byte[nPx];
        int maxGrad = 0;
        for (int y = 1; y < sh - 1; y++)
        {
            for (int x = 1; x < sw - 1; x++)
            {
                int idx = y * sw + x;
                int gx = Math.Abs(dilated[idx + 1] - dilated[idx - 1]);
                int gy = Math.Abs(dilated[idx + sw] - dilated[idx - sw]);
                int cgx = Math.Abs(chroma[idx + 1] - chroma[idx - 1]);
                int cgy = Math.Abs(chroma[idx + sw] - chroma[idx - sw]);
                int rgx = Math.Abs(gray[idx + 1] - gray[idx - 1]) >> 1;
                int rgy = Math.Abs(gray[idx + sw] - gray[idx - sw]) >> 1;
                int mag = Math.Min(255, Math.Max(gx + gy, cgx + cgy) + ((rgx + rgy) >> 1));
                edges[idx] = (byte)mag;
                if (mag > maxGrad) maxGrad = mag;
            }
        }

        static double PolyArea(PointF[] pts)
        {
            double a = 0;
            for (int i = 0; i < 4; i++)
            {
                var p1 = pts[i];
                var p2 = pts[(i + 1) % 4];
                a += p1.X * p2.Y - p2.X * p1.Y;
            }
            return Math.Abs(a) * 0.5;
        }

        static double CornerAngle(PointF prev, PointF cur, PointF next)
        {
            double ax = prev.X - cur.X, ay = prev.Y - cur.Y;
            double bx = next.X - cur.X, by = next.Y - cur.Y;
            double la = Math.Sqrt(ax * ax + ay * ay), lb = Math.Sqrt(bx * bx + by * by);
            if (la < 1e-3 || lb < 1e-3) return 0;
            double cos = Math.Clamp((ax * bx + ay * by) / (la * lb), -1.0, 1.0);
            return Math.Acos(cos) * (180.0 / Math.PI);
        }

        static PointF? Intersect2D(float x1, float y1, float x2, float y2, float x3, float y3, float x4, float y4)
        {
            double denom = (double)(x1 - x2) * (y3 - y4) - (double)(y1 - y2) * (x3 - x4);
            if (Math.Abs(denom) < 1e-4) return null;
            double px = (((double)x1 * y2 - (double)y1 * x2) * (x3 - x4) - (x1 - x2) * ((double)x3 * y4 - (double)y3 * x4)) / denom;
            double py = (((double)x1 * y2 - (double)y1 * x2) * (y3 - y4) - (y1 - y2) * ((double)x3 * y4 - (double)y3 * x4)) / denom;
            return new PointF((float)px, (float)py);
        }

        double ScoreQuad(PointF[] pts, double rectangularity)
        {
            double qArea = PolyArea(pts);
            if (qArea < nPx * 0.12 || qArea > nPx * 0.95) return -1;
            double avgW = (Math.Sqrt(Math.Pow(pts[1].X - pts[0].X, 2) + Math.Pow(pts[1].Y - pts[0].Y, 2)) +
                           Math.Sqrt(Math.Pow(pts[2].X - pts[3].X, 2) + Math.Pow(pts[2].Y - pts[3].Y, 2))) * 0.5;
            double avgH = (Math.Sqrt(Math.Pow(pts[3].X - pts[0].X, 2) + Math.Pow(pts[3].Y - pts[0].Y, 2)) +
                           Math.Sqrt(Math.Pow(pts[2].X - pts[1].X, 2) + Math.Pow(pts[2].Y - pts[1].Y, 2))) * 0.5;
            if (avgW < sw * 0.22 || avgH < sh * 0.22) return -1;
            double aspect = avgW / Math.Max(1.0, avgH);
            if (aspect < 0.35 || aspect > 2.8) return -1;

            double angPen = 0;
            for (int i = 0; i < 4; i++)
            {
                double ang = CornerAngle(pts[(i + 3) % 4], pts[i], pts[(i + 1) % 4]);
                if (ang < 52 || ang > 128) return -1;
                angPen += Math.Abs(90.0 - ang) / 38.0;
            }
            double angleScore = Math.Max(0.0, 1.0 - angPen / 4.0);

            double qcx = (pts[0].X + pts[1].X + pts[2].X + pts[3].X) * 0.25;
            double qcy = (pts[0].Y + pts[1].Y + pts[2].Y + pts[3].Y) * 0.25;
            double edgeSum = 0, contrastSum = 0;
            int strongSides = 0;
            const int samples = 20;

            for (int side = 0; side < 4; side++)
            {
                var p0 = pts[side];
                var p1 = pts[(side + 1) % 4];
                double dxE = p1.X - p0.X, dyE = p1.Y - p0.Y;
                double lenE = Math.Max(1.0, Math.Sqrt(dxE * dxE + dyE * dyE));
                double nx = dyE / lenE, ny = -dxE / lenE;
                double mx = (p0.X + p1.X) * 0.5, my = (p0.Y + p1.Y) * 0.5;
                if ((mx + nx - qcx) * (mx - qcx) + (my + ny - qcy) * (my - qcy) < 0)
                {
                    nx = -nx; ny = -ny;
                }

                double sGrad = 0, sDiff = 0;
                for (int s = 1; s < samples; s++)
                {
                    double t = (double)s / samples;
                    int px = Math.Clamp((int)Math.Round(p0.X + dxE * t), 1, sw - 2);
                    int py = Math.Clamp((int)Math.Round(p0.Y + dyE * t), 1, sh - 2);
                    int maxG = 0;
                    for (int oy = -1; oy <= 1; oy++)
                    {
                        int rOff = (py + oy) * sw;
                        for (int ox = -1; ox <= 1; ox++)
                        {
                            int gVal = edges[rOff + px + ox];
                            if (gVal > maxG) maxG = gVal;
                        }
                    }
                    sGrad += maxG;

                    int ix = Math.Clamp((int)Math.Round(px - nx * 4.0), 0, sw - 1);
                    int iy = Math.Clamp((int)Math.Round(py - ny * 4.0), 0, sh - 1);
                    int ox2 = Math.Clamp((int)Math.Round(px + nx * 4.0), 0, sw - 1);
                    int oy2 = Math.Clamp((int)Math.Round(py + ny * 4.0), 0, sh - 1);
                    int iOff = iy * stride + ix * 4;
                    int oOff = oy2 * stride + ox2 * 4;
                    int cDiff = Math.Abs(buf[iOff] - buf[oOff]) + Math.Abs(buf[iOff + 1] - buf[oOff + 1]) + Math.Abs(buf[iOff + 2] - buf[oOff + 2]);
                    sDiff += Math.Min(180, cDiff);
                }

                double avgG = sGrad / (samples - 1);
                double avgC = sDiff / (samples - 1);
                if (avgG >= 20.0 || avgC >= 40.0) strongSides++;
                edgeSum += Math.Min(1.0, avgG / 68.0);
                contrastSum += Math.Min(1.0, avgC / 92.0);
            }
            if (strongSides < 2) return -1;

            double centerDist = Math.Sqrt(Math.Pow(qcx / sw - 0.5, 2) + Math.Pow(qcy / sh - 0.5, 2));
            double centerScore = Math.Max(0.0, 1.0 - centerDist * 1.5);
            double areaFrac = qArea / nPx;
            double areaScore = (areaFrac >= 0.20 && areaFrac <= 0.88) ? 1.0 : 0.72;
            return (edgeSum / 4.0) * 0.45 + (contrastSum / 4.0) * 0.25 + Math.Min(1.0, rectangularity) * 0.12 + angleScore * 0.10 + (centerScore * 0.5 + areaScore * 0.5) * 0.08;
        }

        PointF[]? bestQuad = null;
        double bestScore = 0.30;
        void TryCandidate(PointF[] pts, double rect, double boost = 1.0)
        {
            double sc = ScoreQuad(pts, rect) * boost;
            if (sc > bestScore)
            {
                bestScore = sc;
                bestQuad = pts;
            }
        }

        // --- ENGINE 1: Clean-Paper-Seeded RGB FloodFill with True 4-Corner Perspective Extremes ---
        int seedX = sw / 2, seedY = sh / 2, bestLum = -1;
        int sx0 = (int)(sw * 0.35), sx1 = (int)(sw * 0.65);
        int sy0 = (int)(sh * 0.35), sy1 = (int)(sh * 0.65);
        for (int y = sy0; y <= sy1; y += 2)
        {
            for (int x = sx0; x <= sx1; x += 2)
            {
                int l = dilated[y * sw + x];
                if (l > bestLum) { bestLum = l; seedX = x; seedY = y; }
            }
        }
        int seedIdx = seedY * sw + seedX;
        byte seedLum = dilated[seedIdx];
        int sOff = seedY * stride + seedX * 4;
        byte seedB = buf[sOff], seedG = buf[sOff + 1], seedR = buf[sOff + 2];

        foreach (var (lumTol, colTol) in new[] { (24, 72), (36, 105) })
        {
            var visited = new byte[nPx];
            var queue = new int[nPx];
            int qHead = 0, qTail = 0;
            queue[qTail++] = seedIdx;
            visited[seedIdx] = 1;

            int bestTlSum = int.MaxValue, bestBrSum = int.MinValue;
            int bestTrDiff = int.MinValue, bestBlDiff = int.MaxValue;
            PointF tl = new(seedX, seedY), tr = new(seedX, seedY), br = new(seedX, seedY), bl = new(seedX, seedY);
            int pHits = 0;

            while (qHead < qTail)
            {
                int cur = queue[qHead++];
                int x = cur % sw;
                int y = cur / sw;
                pHits++;
                int s = x + y, df = x - y;
                if (s < bestTlSum) { bestTlSum = s; tl = new PointF(x, y); }
                if (s > bestBrSum) { bestBrSum = s; br = new PointF(x, y); }
                if (df > bestTrDiff) { bestTrDiff = df; tr = new PointF(x, y); }
                if (df < bestBlDiff) { bestBlDiff = df; bl = new PointF(x, y); }

                if (x > 0) CheckNb(cur - 1, x - 1, y);
                if (x < sw - 1) CheckNb(cur + 1, x + 1, y);
                if (y > 0) CheckNb(cur - sw, x, y - 1);
                if (y < sh - 1) CheckNb(cur + sw, x, y + 1);
            }

            void CheckNb(int n, int nx, int ny)
            {
                if (visited[n] != 0) return;
                if (Math.Abs(dilated[n] - seedLum) >= lumTol) return;
                int noff = ny * stride + nx * 4;
                int cdiff = Math.Abs(buf[noff] - seedB) + Math.Abs(buf[noff + 1] - seedG) + Math.Abs(buf[noff + 2] - seedR);
                if (cdiff < colTol)
                {
                    visited[n] = 1;
                    queue[qTail++] = n;
                }
            }

            double ratio = (double)pHits / nPx;
            if (ratio >= 0.12 && ratio <= 0.94)
            {
                var qPts = new[] { tl, tr, br, bl };
                double qArea = Math.Max(1.0, PolyArea(qPts));
                double rect = Math.Min(1.0, pHits / qArea);
                if (rect >= 0.68) TryCandidate(qPts, rect, 1.03);
            }
        }

        // --- ENGINE 2: Robust 4-Border Median Line Fitting & Perspective Intersection ---
        int edgeThresh = Math.Max(16, (int)(maxGrad * 0.16));
        (float x1, float y1, float x2, float y2)? FitHoriz(int y0, int y1)
        {
            var leftPts = new List<PointF>();
            var rightPts = new List<PointF>();
            for (int x = (int)(sw * 0.14); x <= (int)(sw * 0.86); x += 4)
            {
                int bestY = -1, bestG = edgeThresh;
                for (int y = y0; y <= y1; y++)
                {
                    int g = edges[y * sw + x];
                    if (g > bestG) { bestG = g; bestY = y; }
                }
                if (bestY >= 0)
                {
                    if (x < sw / 2) leftPts.Add(new PointF(x, bestY));
                    else rightPts.Add(new PointF(x, bestY));
                }
            }
            if (leftPts.Count < 3 || rightPts.Count < 3) return null;
            leftPts.Sort((a, b) => a.Y.CompareTo(b.Y));
            rightPts.Sort((a, b) => a.Y.CompareTo(b.Y));
            var pA = leftPts[leftPts.Count / 2];
            var pB = rightPts[rightPts.Count / 2];
            return (pA.X, pA.Y, pB.X, pB.Y);
        }

        (float x1, float y1, float x2, float y2)? FitVert(int x0, int x1)
        {
            var topPts = new List<PointF>();
            var botPts = new List<PointF>();
            for (int y = (int)(sh * 0.14); y <= (int)(sh * 0.86); y += 4)
            {
                int bestX = -1, bestG = edgeThresh;
                for (int x = x0; x <= x1; x++)
                {
                    int g = edges[y * sw + x];
                    if (g > bestG) { bestG = g; bestX = x; }
                }
                if (bestX >= 0)
                {
                    if (y < sh / 2) topPts.Add(new PointF(bestX, y));
                    else botPts.Add(new PointF(bestX, y));
                }
            }
            if (topPts.Count < 3 || botPts.Count < 3) return null;
            topPts.Sort((a, b) => a.X.CompareTo(b.X));
            botPts.Sort((a, b) => a.X.CompareTo(b.X));
            var pA = topPts[topPts.Count / 2];
            var pB = botPts[botPts.Count / 2];
            return (pA.X, pA.Y, pB.X, pB.Y);
        }

        var lT = FitHoriz((int)(sh * 0.02), (int)(sh * 0.44));
        var lB = FitHoriz((int)(sh * 0.56), (int)(sh * 0.97));
        var lL = FitVert((int)(sw * 0.02), (int)(sw * 0.44));
        var lR = FitVert((int)(sw * 0.56), (int)(sw * 0.97));
        if (lT.HasValue && lB.HasValue && lL.HasValue && lR.HasValue)
        {
            var tl = Intersect2D(lT.Value.x1, lT.Value.y1, lT.Value.x2, lT.Value.y2, lL.Value.x1, lL.Value.y1, lL.Value.x2, lL.Value.y2);
            var tr = Intersect2D(lT.Value.x1, lT.Value.y1, lT.Value.x2, lT.Value.y2, lR.Value.x1, lR.Value.y1, lR.Value.x2, lR.Value.y2);
            var br = Intersect2D(lB.Value.x1, lB.Value.y1, lB.Value.x2, lB.Value.y2, lR.Value.x1, lR.Value.y1, lR.Value.x2, lR.Value.y2);
            var bl = Intersect2D(lB.Value.x1, lB.Value.y1, lB.Value.x2, lB.Value.y2, lL.Value.x1, lL.Value.y1, lL.Value.x2, lL.Value.y2);
            if (tl.HasValue && tr.HasValue && br.HasValue && bl.HasValue)
            {
                PointF ClampP(PointF p) => new(Math.Clamp(p.X, 1f, sw - 2f), Math.Clamp(p.Y, 1f, sh - 2f));
                TryCandidate(new[] { ClampP(tl.Value), ClampP(tr.Value), ClampP(br.Value), ClampP(bl.Value) }, 0.92, 1.05);
            }
        }

        // --- ENGINE 3: Border-Background Contrast Connected Fallback (colored cards/certificates) ---
        long sumB = 0, sumG = 0, sumR = 0, cnt = 0;
        for (int x = 0; x < sw; x += 2)
        {
            int oTop = x * 4, oBot = (sh - 1) * stride + x * 4;
            sumB += buf[oTop] + buf[oBot]; sumG += buf[oTop + 1] + buf[oBot + 1]; sumR += buf[oTop + 2] + buf[oBot + 2]; cnt += 2;
        }
        for (int y = 0; y < sh; y += 2)
        {
            int oL = y * stride, oR = y * stride + (sw - 1) * 4;
            sumB += buf[oL] + buf[oR]; sumG += buf[oL + 1] + buf[oR + 1]; sumR += buf[oL + 2] + buf[oR + 2]; cnt += 2;
        }
        double bgB2 = (double)sumB / Math.Max(1, cnt), bgG2 = (double)sumG / Math.Max(1, cnt), bgR2 = (double)sumR / Math.Max(1, cnt);
        int bTl = int.MaxValue, bBr = int.MinValue, bTr = int.MinValue, bBl = int.MaxValue, fgHits = 0;
        PointF cTl = new(0, 0), cTr = new(sw - 1, 0), cBr = new(sw - 1, sh - 1), cBl = new(0, sh - 1);
        for (int y = 2; y < sh - 2; y++)
        {
            for (int x = 2; x < sw - 2; x++)
            {
                int off = y * stride + x * 4;
                double diff = Math.Abs(buf[off] - bgB2) + Math.Abs(buf[off + 1] - bgG2) + Math.Abs(buf[off + 2] - bgR2);
                if (diff > 54)
                {
                    fgHits++;
                    int s = x + y, df = x - y;
                    if (s < bTl) { bTl = s; cTl = new PointF(x, y); }
                    if (s > bBr) { bBr = s; cBr = new PointF(x, y); }
                    if (df > bTr) { bTr = df; cTr = new PointF(x, y); }
                    if (df < bBl) { bBl = df; cBl = new PointF(x, y); }
                }
            }
        }
        if (fgHits > nPx / 10)
        {
            var fgPts = new[] { cTl, cTr, cBr, cBl };
            double qArea = Math.Max(1.0, PolyArea(fgPts));
            TryCandidate(fgPts, Math.Min(1.0, fgHits / qArea), 0.95);
        }

        // Fuse moderate-confidence Neural AI quad with classical edge score
        if (aiRes != null)
        {
            var aiScaled = new[]
            {
                new PointF(aiRes.Quad[0].X * (sw - 1), aiRes.Quad[0].Y * (sh - 1)),
                new PointF(aiRes.Quad[1].X * (sw - 1), aiRes.Quad[1].Y * (sh - 1)),
                new PointF(aiRes.Quad[2].X * (sw - 1), aiRes.Quad[2].Y * (sh - 1)),
                new PointF(aiRes.Quad[3].X * (sw - 1), aiRes.Quad[3].Y * (sh - 1))
            };
            double aiCvSc = ScoreQuad(aiScaled, 0.90);
            double fusedSc = Math.Max(0.42, aiCvSc) + 0.34 * aiRes.Confidence;
            if (fusedSc > bestScore)
            {
                bestScore = fusedSc;
                bestQuad = aiScaled;
            }
        }

        if (bestQuad == null) return aiRes != null ? aiRes.Quad : DefaultQuad();

        PointF Norm(PointF p) => new(
            Math.Clamp(p.X / (sw - 1), 0.01f, 0.99f),
            Math.Clamp(p.Y / (sh - 1), 0.01f, 0.99f));

        return new[] { Norm(bestQuad[0]), Norm(bestQuad[1]), Norm(bestQuad[2]), Norm(bestQuad[3]) };
    }

    /// <summary>
    /// Perspective-warps a quadrilateral region (4 normalized points: TL, TR, BR, BL) into a flat rectangle
    /// using an exact 8x8 Gaussian-elimination homography and bilinear sampling.
    /// </summary>
    public static Bitmap PerspectiveWarp(Bitmap src, PointF[] normQuad)
    {
        if (normQuad == null || normQuad.Length != 4)
            return new Bitmap(src);

        int sw = src.Width;
        int sh = src.Height;

        double[] sx = new double[4];
        double[] sy = new double[4];
        for (int i = 0; i < 4; i++)
        {
            sx[i] = Math.Clamp(normQuad[i].X, 0f, 1f) * (sw - 1);
            sy[i] = Math.Clamp(normQuad[i].Y, 0f, 1f) * (sh - 1);
        }

        static double Dist(double x1, double y1, double x2, double y2) =>
            Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));

        double topW = Dist(sx[0], sy[0], sx[1], sy[1]);
        double botW = Dist(sx[3], sy[3], sx[2], sy[2]);
        double leftH = Dist(sx[0], sy[0], sx[3], sy[3]);
        double rightH = Dist(sx[1], sy[1], sx[2], sy[2]);

        double maxW = Math.Max(topW, botW), minW = Math.Max(1.0, Math.Min(topW, botW));
        double maxH = Math.Max(leftH, rightH), minH = Math.Max(1.0, Math.Min(leftH, rightH));
        double widthSkew = Math.Min(1.45, Math.Sqrt(maxW / minW));
        double heightSkew = Math.Min(1.45, Math.Sqrt(maxH / minH));

        int dstW = Math.Clamp((int)Math.Round(maxW * heightSkew), 64, 2400);
        int dstH = Math.Clamp((int)Math.Round(maxH * widthSkew), 64, 2400);

        // Destination rectangle corners (TL, TR, BR, BL) -> Source quad corners (inverse mapping)
        double[] dx = { 0, dstW - 1, dstW - 1, 0 };
        double[] dy = { 0, 0, dstH - 1, dstH - 1 };

        double[,] a = new double[8, 8];
        double[] b = new double[8];
        for (int i = 0; i < 4; i++)
        {
            double u = dx[i], v = dy[i];
            double x = sx[i], y = sy[i];

            int r1 = i * 2;
            a[r1, 0] = u; a[r1, 1] = v; a[r1, 2] = 1;
            a[r1, 3] = 0; a[r1, 4] = 0; a[r1, 5] = 0;
            a[r1, 6] = -x * u; a[r1, 7] = -x * v;
            b[r1] = x;

            int r2 = r1 + 1;
            a[r2, 0] = 0; a[r2, 1] = 0; a[r2, 2] = 0;
            a[r2, 3] = u; a[r2, 4] = v; a[r2, 5] = 1;
            a[r2, 6] = -y * u; a[r2, 7] = -y * v;
            b[r2] = y;
        }

        double[]? h = SolveLinearSystem8x8(a, b);
        if (h == null)
            return new Bitmap(src);

        using var src32 = new Bitmap(sw, sh, PixelFormat.Format32bppArgb);
        using (var gs = Graphics.FromImage(src32))
            gs.DrawImage(src, 0, 0, sw, sh);

        byte[] srcBuf = ExtractBgraBytes(src32, out int srcStride);
        var dstBmp = new Bitmap(dstW, dstH, PixelFormat.Format32bppArgb);
        byte[] dstBuf = ExtractBgraBytes(dstBmp, out int dstStride);

        double h0 = h[0], h1 = h[1], h2 = h[2];
        double h3 = h[3], h4 = h[4], h5 = h[5];
        double h6 = h[6], h7 = h[7];

        for (int v = 0; v < dstH; v++)
        {
            int dstRow = v * dstStride;
            for (int u = 0; u < dstW; u++)
            {
                double denom = h6 * u + h7 * v + 1.0;
                if (Math.Abs(denom) < 1e-9) continue;

                double fx = (h0 * u + h1 * v + h2) / denom;
                double fy = (h3 * u + h4 * v + h5) / denom;

                int x0 = (int)Math.Floor(fx);
                int y0 = (int)Math.Floor(fy);
                double wx = fx - x0;
                double wy = fy - y0;

                int cx0 = Math.Clamp(x0, 0, sw - 1);
                int cx1 = Math.Clamp(x0 + 1, 0, sw - 1);
                int cy0 = Math.Clamp(y0, 0, sh - 1);
                int cy1 = Math.Clamp(y0 + 1, 0, sh - 1);

                int o00 = cy0 * srcStride + cx0 * 4;
                int o10 = cy0 * srcStride + cx1 * 4;
                int o01 = cy1 * srcStride + cx0 * 4;
                int o11 = cy1 * srcStride + cx1 * 4;

                double w00 = (1.0 - wx) * (1.0 - wy);
                double w10 = wx * (1.0 - wy);
                double w01 = (1.0 - wx) * wy;
                double w11 = wx * wy;

                int dOff = dstRow + u * 4;
                dstBuf[dOff] = (byte)Math.Clamp(Math.Round(srcBuf[o00] * w00 + srcBuf[o10] * w10 + srcBuf[o01] * w01 + srcBuf[o11] * w11), 0, 255);
                dstBuf[dOff + 1] = (byte)Math.Clamp(Math.Round(srcBuf[o00 + 1] * w00 + srcBuf[o10 + 1] * w10 + srcBuf[o01 + 1] * w01 + srcBuf[o11 + 1] * w11), 0, 255);
                dstBuf[dOff + 2] = (byte)Math.Clamp(Math.Round(srcBuf[o00 + 2] * w00 + srcBuf[o10 + 2] * w10 + srcBuf[o01 + 2] * w01 + srcBuf[o11 + 2] * w11), 0, 255);
                dstBuf[dOff + 3] = 255;
            }
        }

        WriteBgraBytes(dstBmp, dstBuf);
        return dstBmp;
    }

    private static double[]? SolveLinearSystem8x8(double[,] a, double[] b)
    {
        const int n = 8;
        double[,] m = new double[n, n + 1];
        for (int r = 0; r < n; r++)
        {
            for (int c = 0; c < n; c++) m[r, c] = a[r, c];
            m[r, n] = b[r];
        }

        for (int col = 0; col < n; col++)
        {
            int pivot = col;
            double maxVal = Math.Abs(m[col, col]);
            for (int r = col + 1; r < n; r++)
            {
                double v = Math.Abs(m[r, col]);
                if (v > maxVal) { maxVal = v; pivot = r; }
            }
            if (maxVal < 1e-12) return null;

            if (pivot != col)
            {
                for (int c = col; c <= n; c++)
                {
                    (m[col, c], m[pivot, c]) = (m[pivot, c], m[col, c]);
                }
            }

            double diag = m[col, col];
            for (int c = col; c <= n; c++) m[col, c] /= diag;

            for (int r = 0; r < n; r++)
            {
                if (r == col) continue;
                double factor = m[r, col];
                if (Math.Abs(factor) < 1e-15) continue;
                for (int c = col; c <= n; c++)
                {
                    m[r, c] -= factor * m[col, c];
                }
            }
        }

        double[] x = new double[n];
        for (int i = 0; i < n; i++) x[i] = m[i, n];
        return x;
    }

    public static Bitmap[] SplitBookPages(Bitmap src)
    {
        int w = src.Width, h = src.Height;
        if (w >= h)
        {
            int halfW = Math.Max(1, w / 2);
            var left = src.Clone(new Rectangle(0, 0, halfW, h), PixelFormat.Format32bppArgb);
            var right = src.Clone(new Rectangle(halfW, 0, Math.Max(1, w - halfW), h), PixelFormat.Format32bppArgb);
            return new[] { left, right };
        }
        else
        {
            int halfH = Math.Max(1, h / 2);
            var top = src.Clone(new Rectangle(0, 0, w, halfH), PixelFormat.Format32bppArgb);
            var bottom = src.Clone(new Rectangle(0, halfH, w, Math.Max(1, h - halfH)), PixelFormat.Format32bppArgb);
            return new[] { top, bottom };
        }
    }

    public static Bitmap SmartEraseClean(Bitmap src)
    {
        var outBmp = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(outBmp)) g.DrawImage(src, 0, 0, src.Width, src.Height);
        byte[] buf = ExtractBgraBytes(outBmp, out int stride);
        int w = outBmp.Width, h = outBmp.Height;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int off = y * stride + x * 4;
                byte b = buf[off], gCol = buf[off + 1], r = buf[off + 2];
                int lum = (r * 299 + gCol * 587 + b * 114) / 1000;
                int sat = Math.Max(r, Math.Max(gCol, b)) - Math.Min(r, Math.Min(gCol, b));
                if (lum > 182 && sat < 42)
                {
                    buf[off] = 255; buf[off + 1] = 255; buf[off + 2] = 255;
                }
                else if (lum < 88)
                {
                    buf[off] = (byte)(b * 0.65); buf[off + 1] = (byte)(gCol * 0.65); buf[off + 2] = (byte)(r * 0.65);
                }
            }
        }
        WriteBgraBytes(outBmp, buf);
        return outBmp;
    }

    /// <summary>
    /// Module 1: Erases colored handwriting ink (blue/red/green pen markings) to pure white
    /// while darkening low-saturation printed black text for crisp printable exam/question papers.
    /// </summary>
    public static Bitmap EraseHandwriting(Bitmap src)
    {
        var outBmp = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(outBmp)) g.DrawImage(src, 0, 0, src.Width, src.Height);
        byte[] buf = ExtractBgraBytes(outBmp, out int stride);
        int w = outBmp.Width, h = outBmp.Height;

        for (int y = 0; y < h; y++)
        {
            int row = y * stride;
            for (int x = 0; x < w; x++)
            {
                int off = row + x * 4;
                int b = buf[off];
                int gCol = buf[off + 1];
                int r = buf[off + 2];

                int maxC = Math.Max(r, Math.Max(gCol, b));
                int minC = Math.Min(r, Math.Min(gCol, b));
                int sat = maxC - minC;
                int lum = (r * 299 + gCol * 587 + b * 114) / 1000;

                bool isColoredInk = sat > 45 || (b - r) > 22 || (r - b) > 24 || (gCol - Math.Max(r, b)) > 20;
                if (isColoredInk)
                {
                    buf[off] = 255;
                    buf[off + 1] = 255;
                    buf[off + 2] = 255;
                    buf[off + 3] = 255;
                }
                else if (lum < 130 && sat < 35)
                {
                    byte v = (byte)Math.Clamp((int)Math.Round(lum * 0.62), 0, 255);
                    buf[off] = v;
                    buf[off + 1] = v;
                    buf[off + 2] = v;
                    buf[off + 3] = 255;
                }
                else if (lum > 186 && sat < 35)
                {
                    buf[off] = 255;
                    buf[off + 1] = 255;
                    buf[off + 2] = 255;
                    buf[off + 3] = 255;
                }
                else
                {
                    buf[off + 3] = 255;
                }
            }
        }

        WriteBgraBytes(outBmp, buf);
        return outBmp;
    }

    /// <summary>
    /// Module 2: Screen De-Moiré filter using 3x3 edge-preserving bilateral chroma smoothing
    /// (suppresses rainbow moiré lines from photographed screens while keeping text luminance edges sharp).
    /// </summary>
    public static Bitmap RemoveMoire(Bitmap src)
    {
        int w = src.Width, h = src.Height;
        var outBmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(outBmp)) g.DrawImage(src, 0, 0, w, h);

        byte[] srcBuf = ExtractBgraBytes(outBmp, out int stride);
        byte[] dstBuf = new byte[srcBuf.Length];

        float[] yArr = new float[w * h];
        float[] cbArr = new float[w * h];
        float[] crArr = new float[w * h];

        for (int y = 0; y < h; y++)
        {
            int row = y * stride;
            int idxRow = y * w;
            for (int x = 0; x < w; x++)
            {
                int off = row + x * 4;
                float b = srcBuf[off];
                float gCol = srcBuf[off + 1];
                float r = srcBuf[off + 2];
                int idx = idxRow + x;

                yArr[idx] = 0.299f * r + 0.587f * gCol + 0.114f * b;
                cbArr[idx] = -0.168736f * r - 0.331264f * gCol + 0.5f * b;
                crArr[idx] = 0.5f * r - 0.418688f * gCol - 0.081312f * b;
            }
        }

        for (int y = 0; y < h; y++)
        {
            int row = y * stride;
            int idxRow = y * w;
            for (int x = 0; x < w; x++)
            {
                int cIdx = idxRow + x;
                float cY = yArr[cIdx];

                float sumCb = 0f, sumCr = 0f, wChromaSum = 0f;
                float sumY = 0f, wLumaSum = 0f;

                for (int dy = -1; dy <= 1; dy++)
                {
                    int ny = Math.Clamp(y + dy, 0, h - 1);
                    int nRow = ny * w;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = Math.Clamp(x + dx, 0, w - 1);
                        int nIdx = nRow + nx;
                        float nY = yArr[nIdx];
                        float diffY = Math.Abs(nY - cY);

                        // Edge-preserving bilateral weights: broad for chroma, tight for luma
                        float wc = 1f / (1f + diffY * 0.05f);
                        sumCb += cbArr[nIdx] * wc;
                        sumCr += crArr[nIdx] * wc;
                        wChromaSum += wc;

                        float wy = 1f / (1f + diffY * diffY * 0.008f);
                        sumY += nY * wy;
                        wLumaSum += wy;
                    }
                }

                float cleanY = cY * 0.72f + (sumY / Math.Max(0.0001f, wLumaSum)) * 0.28f;
                float outY = (cleanY - 128f) * 1.08f + 131f;
                float outCb = (sumCb / Math.Max(0.0001f, wChromaSum)) * 0.85f;
                float outCr = (sumCr / Math.Max(0.0001f, wChromaSum)) * 0.85f;

                float rOut = outY + 1.402f * outCr;
                float gOut = outY - 0.344136f * outCb - 0.714136f * outCr;
                float bOut = outY + 1.772f * outCb;

                int off = row + x * 4;
                dstBuf[off] = (byte)Math.Clamp(Math.Round(bOut), 0, 255);
                dstBuf[off + 1] = (byte)Math.Clamp(Math.Round(gOut), 0, 255);
                dstBuf[off + 2] = (byte)Math.Clamp(Math.Round(rOut), 0, 255);
                dstBuf[off + 3] = 255;
            }
        }

        WriteBgraBytes(outBmp, dstBuf);
        return outBmp;
    }

    /// <summary>
    /// Module 2: HD Sharpen Restore using a 3x3 Gaussian unsharp mask (amount 1.35) + contrast boost.
    /// </summary>
    public static Bitmap HdRestoreSharpen(Bitmap src)
    {
        int w = src.Width, h = src.Height;
        var outBmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(outBmp)) g.DrawImage(src, 0, 0, w, h);

        byte[] srcBuf = ExtractBgraBytes(outBmp, out int stride);
        byte[] dstBuf = new byte[srcBuf.Length];

        const float amount = 1.35f;
        const float contrast = 1.12f;

        for (int y = 0; y < h; y++)
        {
            int yPrev = Math.Max(0, y - 1) * stride;
            int yCurr = y * stride;
            int yNext = Math.Min(h - 1, y + 1) * stride;

            for (int x = 0; x < w; x++)
            {
                int xPrev = Math.Max(0, x - 1) * 4;
                int xCurr = x * 4;
                int xNext = Math.Min(w - 1, x + 1) * 4;

                int o00 = yPrev + xPrev, o10 = yPrev + xCurr, o20 = yPrev + xNext;
                int o01 = yCurr + xPrev, o11 = yCurr + xCurr, o21 = yCurr + xNext;
                int o02 = yNext + xPrev, o12 = yNext + xCurr, o22 = yNext + xNext;

                float blurB = (srcBuf[o00] + 2f * srcBuf[o10] + srcBuf[o20] +
                               2f * srcBuf[o01] + 4f * srcBuf[o11] + 2f * srcBuf[o21] +
                               srcBuf[o02] + 2f * srcBuf[o12] + srcBuf[o22]) / 16f;
                float blurG = (srcBuf[o00 + 1] + 2f * srcBuf[o10 + 1] + srcBuf[o20 + 1] +
                               2f * srcBuf[o01 + 1] + 4f * srcBuf[o11 + 1] + 2f * srcBuf[o21 + 1] +
                               srcBuf[o02 + 1] + 2f * srcBuf[o12 + 1] + srcBuf[o22 + 1]) / 16f;
                float blurR = (srcBuf[o00 + 2] + 2f * srcBuf[o10 + 2] + srcBuf[o20 + 2] +
                               2f * srcBuf[o01 + 2] + 4f * srcBuf[o11 + 2] + 2f * srcBuf[o21 + 2] +
                               srcBuf[o02 + 2] + 2f * srcBuf[o12 + 2] + srcBuf[o22 + 2]) / 16f;

                float origB = srcBuf[o11];
                float origG = srcBuf[o11 + 1];
                float origR = srcBuf[o11 + 2];

                float sharpB = origB + amount * (origB - blurB);
                float sharpG = origG + amount * (origG - blurG);
                float sharpR = origR + amount * (origR - blurR);

                float finalB = (sharpB - 128f) * contrast + 132f;
                float finalG = (sharpG - 128f) * contrast + 132f;
                float finalR = (sharpR - 128f) * contrast + 132f;

                dstBuf[o11] = (byte)Math.Clamp(Math.Round(finalB), 0, 255);
                dstBuf[o11 + 1] = (byte)Math.Clamp(Math.Round(finalG), 0, 255);
                dstBuf[o11 + 2] = (byte)Math.Clamp(Math.Round(finalR), 0, 255);
                dstBuf[o11 + 3] = 255;
            }
        }

        WriteBgraBytes(outBmp, dstBuf);
        return outBmp;
    }

    /// <summary>
    /// Removes light-gray and pale-colored diagonal watermarks from documents by normalizing
    /// illumination via RemoveDocumentShadows(src, 0.90f), whitening pale watermark pixels to pure
    /// white, and darkening crisp low-chroma black text.
    /// </summary>
    public static Bitmap RemoveWatermark(Bitmap src)
    {
        using var shadowClean = RemoveDocumentShadows(src, 0.90f);
        int w = shadowClean.Width, h = shadowClean.Height;
        var outBmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(outBmp))
            g.DrawImage(shadowClean, 0, 0, w, h);

        byte[] buf = ExtractBgraBytes(outBmp, out int stride);
        for (int y = 0; y < h; y++)
        {
            int row = y * stride;
            for (int x = 0; x < w; x++)
            {
                int off = row + x * 4;
                int b = buf[off];
                int gCol = buf[off + 1];
                int r = buf[off + 2];

                int lum = (r * 299 + gCol * 587 + b * 114) / 1000;
                int maxC = Math.Max(r, Math.Max(gCol, b));
                int minC = Math.Min(r, Math.Min(gCol, b));
                int chroma = maxC - minC;

                if (lum > 152 || (lum > 120 && chroma > 28))
                {
                    buf[off] = 255;
                    buf[off + 1] = 255;
                    buf[off + 2] = 255;
                    buf[off + 3] = 255;
                }
                else if (lum < 115 && chroma < 35)
                {
                    buf[off] = (byte)Math.Clamp((int)Math.Round(b * 0.58), 0, 255);
                    buf[off + 1] = (byte)Math.Clamp((int)Math.Round(gCol * 0.58), 0, 255);
                    buf[off + 2] = (byte)Math.Clamp((int)Math.Round(r * 0.58), 0, 255);
                    buf[off + 3] = 255;
                }
                else
                {
                    float t = Math.Clamp((lum - 115f) / 37f, 0f, 1f);
                    float lift = t * 0.55f;
                    buf[off] = (byte)Math.Clamp((int)Math.Round(b + (255 - b) * lift), 0, 255);
                    buf[off + 1] = (byte)Math.Clamp((int)Math.Round(gCol + (255 - gCol) * lift), 0, 255);
                    buf[off + 2] = (byte)Math.Clamp((int)Math.Round(r + (255 - r) * lift), 0, 255);
                    buf[off + 3] = 255;
                }
            }
        }

        WriteBgraBytes(outBmp, buf);
        return outBmp;
    }

    /// <summary>
    /// Restores faded photos and aged documents via per-channel 2%..98% histogram contrast stretch,
    /// gentle 1.18x saturation lift, and 3x3 Gaussian unsharp mask sharpening.
    /// </summary>
    public static Bitmap RestoreOldPhoto(Bitmap src)
    {
        int w = src.Width, h = src.Height;
        var outBmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(outBmp))
            g.DrawImage(src, 0, 0, w, h);

        if (w < 4 || h < 4) return outBmp;

        byte[] buf = ExtractBgraBytes(outBmp, out int stride);
        int[] histB = new int[256];
        int[] histG = new int[256];
        int[] histR = new int[256];
        int totalPx = w * h;

        for (int y = 0; y < h; y++)
        {
            int row = y * stride;
            for (int x = 0; x < w; x++)
            {
                int off = row + x * 4;
                histB[buf[off]]++;
                histG[buf[off + 1]]++;
                histR[buf[off + 2]]++;
            }
        }

        static (int Lo, int Hi) FindPercentiles(int[] hist, int total)
        {
            int lowTarget = Math.Max(0, (int)(total * 0.02));
            int highTarget = Math.Max(lowTarget + 1, (int)(total * 0.98));
            int acc = 0, lo = 0, hi = 255;
            bool foundLo = false;
            for (int i = 0; i < 256; i++)
            {
                acc += hist[i];
                if (!foundLo && acc >= lowTarget) { lo = i; foundLo = true; }
                if (acc >= highTarget) { hi = i; break; }
            }
            if (hi - lo < 12) { lo = 0; hi = 255; }
            return (lo, hi);
        }

        var (loB, hiB) = FindPercentiles(histB, totalPx);
        var (loG, hiG) = FindPercentiles(histG, totalPx);
        var (loR, hiR) = FindPercentiles(histR, totalPx);

        float scaleB = 255f / (hiB - loB);
        float scaleG = 255f / (hiG - loG);
        float scaleR = 255f / (hiR - loR);

        byte[] stretched = new byte[buf.Length];
        const float satFactor = 1.18f;

        for (int y = 0; y < h; y++)
        {
            int row = y * stride;
            for (int x = 0; x < w; x++)
            {
                int off = row + x * 4;
                float sb = Math.Clamp((buf[off] - loB) * scaleB, 0f, 255f);
                float sg = Math.Clamp((buf[off + 1] - loG) * scaleG, 0f, 255f);
                float sr = Math.Clamp((buf[off + 2] - loR) * scaleR, 0f, 255f);

                float lum = 0.299f * sr + 0.587f * sg + 0.114f * sb;
                float outB = lum + (sb - lum) * satFactor;
                float outG = lum + (sg - lum) * satFactor;
                float outR = lum + (sr - lum) * satFactor;

                stretched[off] = (byte)Math.Clamp(Math.Round(outB), 0, 255);
                stretched[off + 1] = (byte)Math.Clamp(Math.Round(outG), 0, 255);
                stretched[off + 2] = (byte)Math.Clamp(Math.Round(outR), 0, 255);
                stretched[off + 3] = 255;
            }
        }

        byte[] dstBuf = new byte[buf.Length];
        const float sharpAmount = 0.90f;

        for (int y = 0; y < h; y++)
        {
            int yPrev = Math.Max(0, y - 1) * stride;
            int yCurr = y * stride;
            int yNext = Math.Min(h - 1, y + 1) * stride;

            for (int x = 0; x < w; x++)
            {
                int xPrev = Math.Max(0, x - 1) * 4;
                int xCurr = x * 4;
                int xNext = Math.Min(w - 1, x + 1) * 4;

                int o00 = yPrev + xPrev, o10 = yPrev + xCurr, o20 = yPrev + xNext;
                int o01 = yCurr + xPrev, o11 = yCurr + xCurr, o21 = yCurr + xNext;
                int o02 = yNext + xPrev, o12 = yNext + xCurr, o22 = yNext + xNext;

                float blurB = (stretched[o00] + 2f * stretched[o10] + stretched[o20] +
                               2f * stretched[o01] + 4f * stretched[o11] + 2f * stretched[o21] +
                               stretched[o02] + 2f * stretched[o12] + stretched[o22]) / 16f;
                float blurG = (stretched[o00 + 1] + 2f * stretched[o10 + 1] + stretched[o20 + 1] +
                               2f * stretched[o01 + 1] + 4f * stretched[o11 + 1] + 2f * stretched[o21 + 1] +
                               stretched[o02 + 1] + 2f * stretched[o12 + 1] + stretched[o22 + 1]) / 16f;
                float blurR = (stretched[o00 + 2] + 2f * stretched[o10 + 2] + stretched[o20 + 2] +
                               2f * stretched[o01 + 2] + 4f * stretched[o11 + 2] + 2f * stretched[o21 + 2] +
                               stretched[o02 + 2] + 2f * stretched[o12 + 2] + stretched[o22 + 2]) / 16f;

                float origB = stretched[o11];
                float origG = stretched[o11 + 1];
                float origR = stretched[o11 + 2];

                float finalB = origB + sharpAmount * (origB - blurB);
                float finalG = origG + sharpAmount * (origG - blurG);
                float finalR = origR + sharpAmount * (origR - blurR);

                dstBuf[o11] = (byte)Math.Clamp(Math.Round(finalB), 0, 255);
                dstBuf[o11 + 1] = (byte)Math.Clamp(Math.Round(finalG), 0, 255);
                dstBuf[o11 + 2] = (byte)Math.Clamp(Math.Round(finalR), 0, 255);
                dstBuf[o11 + 3] = 255;
            }
        }

        WriteBgraBytes(outBmp, dstBuf);
        return outBmp;
    }

    /// <summary>
    /// AI Sub-Pixel Corner Snapping: snaps normalized 4-point AI quad (±6px perpendicular Sobel gradient)
    /// on a 300px luminance map and intersects the refined edges (max 3.5% shift per corner).
    /// </summary>
    public static PointF[] RefineQuadSubPixel(Bitmap src, PointF[] quad)
    {
        if (src == null || quad == null || quad.Length != 4) return quad ?? Array.Empty<PointF>();
        try
        {
            int w = src.Width, h = src.Height;
            if (w < 32 || h < 32) return quad;
            float scale = Math.Min(1f, 300f / Math.Max(w, h));
            int sw = Math.Max(48, (int)Math.Round(w * scale));
            int sh = Math.Max(48, (int)Math.Round(h * scale));

            using var small = new Bitmap(sw, sh, PixelFormat.Format32bppArgb);
            using (var gs = Graphics.FromImage(small))
            {
                gs.InterpolationMode = InterpolationMode.Bilinear;
                gs.DrawImage(src, 0, 0, sw, sh);
            }
            byte[] buf = ExtractBgraBytes(small, out int stride);
            int[] lum = new int[sw * sh];
            for (int y = 0; y < sh; y++)
            {
                int row = y * stride;
                int lRow = y * sw;
                for (int x = 0; x < sw; x++)
                {
                    int off = row + x * 4;
                    lum[lRow + x] = (buf[off + 2] * 299 + buf[off + 1] * 587 + buf[off] * 114) / 1000;
                }
            }

            float[] grad = new float[sw * sh];
            for (int y = 1; y < sh - 1; y++)
            {
                int row = y * sw;
                for (int x = 1; x < sw - 1; x++)
                {
                    int gx = -lum[row - sw + x - 1] + lum[row - sw + x + 1]
                             - 2 * lum[row + x - 1] + 2 * lum[row + x + 1]
                             - lum[row + sw + x - 1] + lum[row + sw + x + 1];
                    int gy = -lum[row - sw + x - 1] - 2 * lum[row - sw + x] - lum[row - sw + x + 1]
                             + lum[row + sw + x - 1] + 2 * lum[row + sw + x] + lum[row + sw + x + 1];
                    grad[row + x] = (Math.Abs(gx) + Math.Abs(gy)) * 0.25f;
                }
            }

            float[] qx = new float[4], qy = new float[4];
            for (int k = 0; k < 4; k++)
            {
                qx[k] = quad[k].X * sw;
                qy[k] = quad[k].Y * sh;
            }

            float[] lineA = new float[4], lineB = new float[4], lineC = new float[4];
            for (int k = 0; k < 4; k++)
            {
                int n = (k + 1) & 3;
                float dx = qx[n] - qx[k], dy = qy[n] - qy[k];
                float len = MathF.Sqrt(dx * dx + dy * dy);
                if (len < 12f) return quad;
                float nx = -dy / len, ny = dx / len;

                float bestOff = 0f, bestScore = -1f;
                for (int off = -6; off <= 6; off++)
                {
                    float sum = 0f;
                    int cnt = 0;
                    for (int s = 2; s <= 10; s++)
                    {
                        float t = s / 12f;
                        int sx = (int)MathF.Round(qx[k] + dx * t + nx * off);
                        int sy = (int)MathF.Round(qy[k] + dy * t + ny * off);
                        if (sx >= 1 && sx < sw - 1 && sy >= 1 && sy < sh - 1)
                        {
                            sum += grad[sy * sw + sx];
                            cnt++;
                        }
                    }
                    float score = (cnt > 0 ? sum / cnt : 0f) - Math.Abs(off) * 0.6f;
                    if (score > bestScore) { bestScore = score; bestOff = off; }
                }
                float shift = bestScore >= 28f ? bestOff : 0f;
                float px0 = qx[k] + nx * shift;
                float py0 = qy[k] + ny * shift;
                lineA[k] = nx;
                lineB[k] = ny;
                lineC[k] = nx * px0 + ny * py0;
            }

            var outQuad = new PointF[4];
            float maxShiftX = sw * 0.035f, maxShiftY = sh * 0.035f;
            for (int k = 0; k < 4; k++)
            {
                int prev = (k + 3) & 3;
                float det = lineA[prev] * lineB[k] - lineA[k] * lineB[prev];
                float ix = qx[k], iy = qy[k];
                if (Math.Abs(det) > 0.08f)
                {
                    float cx = (lineC[prev] * lineB[k] - lineC[k] * lineB[prev]) / det;
                    float cy = (lineA[prev] * lineC[k] - lineA[k] * lineC[prev]) / det;
                    if (Math.Abs(cx - qx[k]) <= maxShiftX && Math.Abs(cy - qy[k]) <= maxShiftY)
                    {
                        ix = cx;
                        iy = cy;
                    }
                }
                outQuad[k] = new PointF(
                    Math.Clamp(ix / sw, 0.005f, 0.995f),
                    Math.Clamp(iy / sh, 0.005f, 0.995f));
            }
            return outQuad;
        }
        catch
        {
            return quad;
        }
    }

    /// <summary>
    /// AI Curved / Folded Page Dewarping (📐 কার্ভ ফ্ল্যাটেন):
    /// Estimates 16-column top/bottom arch profile, unwraps cylindrical book spine,
    /// lifts spine shadow, and applies BGRA bilinear mesh remap.
    /// </summary>
    public static Bitmap DewarpCurvedDocument(Bitmap src)
    {
        int w = src.Width, h = src.Height;
        var outBmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(outBmp)) g.DrawImage(src, 0, 0, w, h);
        if (w < 64 || h < 64) return outBmp;

        byte[] sBuf = ExtractBgraBytes(outBmp, out int stride);
        const int cols = 16;
        float[] topY = new float[cols];
        float[] botY = new float[cols];
        int yStep = Math.Max(1, h / 200);

        for (int c = 0; c < cols; c++)
        {
            int x = Math.Min(w - 1, (int)Math.Round(((c + 0.5) * w) / cols));
            int tFound = 0, bFound = h - 1;
            for (int y = 1; y < h / 3; y += yStep)
            {
                int off = y * stride + x * 4;
                int lum = (sBuf[off + 2] * 299 + sBuf[off + 1] * 587 + sBuf[off] * 114) / 1000;
                if (lum > 115) { tFound = y; break; }
            }
            for (int y = h - 2; y > (h * 2) / 3; y -= yStep)
            {
                int off = y * stride + x * 4;
                int lum = (sBuf[off + 2] * 299 + sBuf[off + 1] * 587 + sBuf[off] * 114) / 1000;
                if (lum > 115) { bFound = y; break; }
            }
            topY[c] = tFound / (float)h;
            botY[c] = bFound / (float)h;
        }

        float edgeTop = (topY[0] + topY[1] + topY[cols - 2] + topY[cols - 1]) * 0.25f;
        float midTop = (topY[cols / 2 - 1] + topY[cols / 2]) * 0.5f;
        float edgeBot = (botY[0] + botY[1] + botY[cols - 2] + botY[cols - 1]) * 0.25f;
        float midBot = (botY[cols / 2 - 1] + botY[cols / 2]) * 0.5f;

        float archTop = Math.Clamp(midTop - edgeTop, -0.07f, 0.07f);
        float archBot = Math.Clamp(midBot - edgeBot, -0.07f, 0.07f);
        if (Math.Abs(archTop) < 0.008f && Math.Abs(archBot) < 0.008f)
        {
            archTop = 0.022f;
            archBot = -0.022f;
        }

        byte[] dBuf = new byte[sBuf.Length];
        int w1 = w - 1, h1 = h - 1;
        for (int y = 0; y < h; y++)
        {
            float ny = y / (float)h1;
            int dRow = y * stride;
            for (int x = 0; x < w; x++)
            {
                float nx = (x / (float)w1) * 2f - 1f;
                float parabola = 1f - nx * nx;
                float sxNorm = nx + 0.035f * nx * parabola;
                float fx = Math.Clamp(((sxNorm + 1f) * 0.5f) * w1, 0f, w1);
                float fy = Math.Clamp(y + ((1f - ny) * archTop + ny * archBot) * parabola * h, 0f, h1);

                int x0 = (int)fx, y0 = (int)fy;
                int x1 = Math.Min(w1, x0 + 1), y1 = Math.Min(h1, y0 + 1);
                float tx = fx - x0, ty = fy - y0;
                float itx = 1f - tx, ity = 1f - ty;

                int i00 = y0 * stride + x0 * 4;
                int i10 = y0 * stride + x1 * 4;
                int i01 = y1 * stride + x0 * 4;
                int i11 = y1 * stride + x1 * 4;

                float spineLift = 1f + 0.07f * MathF.Exp(-nx * nx * 18f);
                int dOff = dRow + x * 4;
                for (int ch = 0; ch < 3; ch++)
                {
                    float v = (sBuf[i00 + ch] * itx + sBuf[i10 + ch] * tx) * ity
                            + (sBuf[i01 + ch] * itx + sBuf[i11 + ch] * tx) * ty;
                    dBuf[dOff + ch] = (byte)Math.Clamp(Math.Round(v * spineLift), 0, 255);
                }
                dBuf[dOff + 3] = 255;
            }
        }
        WriteBgraBytes(outBmp, dBuf);
        return outBmp;
    }

    /// <summary>
    /// AI Super Filter (🌟 AI সুপার ফিল্টার):
    /// 2-scale morphological illumination division (medium kernel removes wrinkles/creases,
    /// large kernel removes broad shadows) + glare recovery + vibrancy + unsharp text sharpen.
    /// </summary>
    public static Bitmap ApplyAiSuperFilter(Bitmap src)
    {
        int w = src.Width, h = src.Height;
        var outBmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(outBmp)) g.DrawImage(src, 0, 0, w, h);
        if (w < 8 || h < 8) return outBmp;

        byte[] buf = ExtractBgraBytes(outBmp, out int stride);
        float scale = Math.Min(1f, 256f / Math.Max(w, h));
        int sw = Math.Max(32, (int)Math.Round(w * scale));
        int sh = Math.Max(32, (int)Math.Round(h * scale));

        float[] sB = new float[sw * sh], sG = new float[sw * sh], sR = new float[sw * sh];
        for (int y = 0; y < sh; y++)
        {
            int sy = Math.Min(h - 1, (y * h) / sh);
            for (int x = 0; x < sw; x++)
            {
                int sx = Math.Min(w - 1, (x * w) / sw);
                int off = sy * stride + sx * 4;
                int si = y * sw + x;
                sB[si] = buf[off];
                sG[si] = buf[off + 1];
                sR[si] = buf[off + 2];
            }
        }

        float[] DilateAndBlur(float[] srcArr, int rad)
        {
            float[] tmp = new float[sw * sh];
            float[] dil = new float[sw * sh];
            for (int y = 0; y < sh; y++)
            {
                int row = y * sw;
                for (int x = 0; x < sw; x++)
                {
                    float m = 0;
                    int x0 = Math.Max(0, x - rad), x1 = Math.Min(sw - 1, x + rad);
                    for (int k = x0; k <= x1; k++) if (srcArr[row + k] > m) m = srcArr[row + k];
                    tmp[row + x] = m;
                }
            }
            for (int y = 0; y < sh; y++)
            {
                int y0 = Math.Max(0, y - rad), y1 = Math.Min(sh - 1, y + rad);
                for (int x = 0; x < sw; x++)
                {
                    float m = 0;
                    for (int k = y0; k <= y1; k++) if (tmp[k * sw + x] > m) m = tmp[k * sw + x];
                    dil[y * sw + x] = m;
                }
            }
            float[] res = new float[sw * sh];
            for (int y = 0; y < sh; y++)
            {
                int row = y * sw;
                for (int x = 0; x < sw; x++)
                {
                    float sum = 0; int cnt = 0;
                    int x0 = Math.Max(0, x - rad), x1 = Math.Min(sw - 1, x + rad);
                    for (int k = x0; k <= x1; k++) { sum += dil[row + k]; cnt++; }
                    tmp[row + x] = sum / cnt;
                }
            }
            for (int y = 0; y < sh; y++)
            {
                int y0 = Math.Max(0, y - rad), y1 = Math.Min(sh - 1, y + rad);
                for (int x = 0; x < sw; x++)
                {
                    float sum = 0; int cnt = 0;
                    for (int k = y0; k <= y1; k++) { sum += tmp[k * sw + x]; cnt++; }
                    res[y * sw + x] = sum / cnt;
                }
            }
            return res;
        }

        int rMed = Math.Max(3, Math.Min(sw, sh) / 36);
        int rBig = Math.Max(8, Math.Min(sw, sh) / 12);
        float[] bgB1 = DilateAndBlur(sB, rMed), bgG1 = DilateAndBlur(sG, rMed), bgR1 = DilateAndBlur(sR, rMed);
        float[] bgB2 = DilateAndBlur(sB, rBig), bgG2 = DilateAndBlur(sG, rBig), bgR2 = DilateAndBlur(sR, rBig);

        byte[] norm = new byte[buf.Length];
        for (int y = 0; y < h; y++)
        {
            float fy = (y * (sh - 1)) / (float)Math.Max(1, h - 1);
            int y0 = (int)fy, y1 = Math.Min(sh - 1, y0 + 1);
            float ty = fy - y0;
            int row = y * stride;
            for (int x = 0; x < w; x++)
            {
                float fx = (x * (sw - 1)) / (float)Math.Max(1, w - 1);
                int x0 = (int)fx, x1 = Math.Min(sw - 1, x0 + 1);
                float tx = fx - x0;
                int i00 = y0 * sw + x0, i10 = y0 * sw + x1, i01 = y1 * sw + x0, i11 = y1 * sw + x1;

                float Sample(float[] a1, float[] a2)
                {
                    float v1 = (a1[i00] * (1f - tx) + a1[i10] * tx) * (1f - ty) + (a1[i01] * (1f - tx) + a1[i11] * tx) * ty;
                    float v2 = (a2[i00] * (1f - tx) + a2[i10] * tx) * (1f - ty) + (a2[i01] * (1f - tx) + a2[i11] * tx) * ty;
                    return Math.Max(28f, v1 * 0.45f + v2 * 0.55f);
                }

                int off = row + x * 4;
                float b0 = buf[off], g0 = buf[off + 1], r0 = buf[off + 2];
                float b = Math.Min(255f, (b0 / Sample(bgB1, bgB2)) * 248f) * 0.82f + b0 * 0.18f;
                float gVal = Math.Min(255f, (g0 / Sample(bgG1, bgG2)) * 248f) * 0.82f + g0 * 0.18f;
                float r = Math.Min(255f, (r0 / Sample(bgR1, bgR2)) * 248f) * 0.82f + r0 * 0.18f;

                b = Math.Clamp((b - 128f) * 1.16f + 132f, 0f, 255f);
                gVal = Math.Clamp((gVal - 128f) * 1.16f + 132f, 0f, 255f);
                r = Math.Clamp((r - 128f) * 1.16f + 132f, 0f, 255f);
                float avg = (r + gVal + b) / 3f;

                norm[off] = (byte)Math.Clamp(Math.Round(avg + (b - avg) * 1.14f), 0, 255);
                norm[off + 1] = (byte)Math.Clamp(Math.Round(avg + (gVal - avg) * 1.14f), 0, 255);
                norm[off + 2] = (byte)Math.Clamp(Math.Round(avg + (r - avg) * 1.14f), 0, 255);
                norm[off + 3] = 255;
            }
        }

        // Crisp 3x3 unsharp text sharpening
        byte[] dstBuf = new byte[buf.Length];
        const float sharpAmt = 0.85f;
        for (int y = 0; y < h; y++)
        {
            int yP = Math.Max(0, y - 1) * stride, yC = y * stride, yN = Math.Min(h - 1, y + 1) * stride;
            for (int x = 0; x < w; x++)
            {
                int xP = Math.Max(0, x - 1) * 4, xC = x * 4, xN = Math.Min(w - 1, x + 1) * 4;
                int o11 = yC + xC;
                for (int ch = 0; ch < 3; ch++)
                {
                    float blur = (norm[yP + xP + ch] + 2f * norm[yP + xC + ch] + norm[yP + xN + ch]
                                + 2f * norm[yC + xP + ch] + 4f * norm[o11 + ch] + 2f * norm[yC + xN + ch]
                                + norm[yN + xP + ch] + 2f * norm[yN + xC + ch] + norm[yN + xN + ch]) / 16f;
                    float orig = norm[o11 + ch];
                    dstBuf[o11 + ch] = (byte)Math.Clamp(Math.Round(orig + sharpAmt * (orig - blur)), 0, 255);
                }
                dstBuf[o11 + 3] = 255;
            }
        }
        WriteBgraBytes(outBmp, dstBuf);
        return outBmp;
    }

    /// <summary>
    /// Module 3: Pixelates a brushed circular region directly on the bitmap into aligned blockSize x blockSize mosaic tiles.
    /// </summary>
    public static void ApplyMosaicBrush(Bitmap bmp, Point center, int radius = 24, int blockSize = 14)
    {
        if (bmp == null || bmp.Width <= 0 || bmp.Height <= 0) return;
        blockSize = Math.Max(4, blockSize);
        radius = Math.Max(blockSize, radius);

        int minBx = Math.Max(0, (center.X - radius) / blockSize);
        int maxBx = Math.Min((bmp.Width - 1) / blockSize, (center.X + radius) / blockSize);
        int minBy = Math.Max(0, (center.Y - radius) / blockSize);
        int maxBy = Math.Min((bmp.Height - 1) / blockSize, (center.Y + radius) / blockSize);

        int x0 = minBx * blockSize;
        int y0 = minBy * blockSize;
        int x1 = Math.Min(bmp.Width, (maxBx + 1) * blockSize);
        int y1 = Math.Min(bmp.Height, (maxBy + 1) * blockSize);
        if (x1 <= x0 || y1 <= y0) return;

        var rect = new Rectangle(x0, y0, x1 - x0, y1 - y0);
        BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            int stride = data.Stride;
            byte[] buf = new byte[stride * rect.Height];
            Marshal.Copy(data.Scan0, buf, 0, buf.Length);

            float reachSq = (radius + blockSize * 0.45f) * (radius + blockSize * 0.45f);

            for (int by = minBy; by <= maxBy; by++)
            {
                int py0 = Math.Max(y0, by * blockSize);
                int py1 = Math.Min(y1, (by + 1) * blockSize);
                float bcy = (py0 + py1) * 0.5f;

                for (int bx = minBx; bx <= maxBx; bx++)
                {
                    int px0 = Math.Max(x0, bx * blockSize);
                    int px1 = Math.Min(x1, (bx + 1) * blockSize);
                    float bcx = (px0 + px1) * 0.5f;

                    float dx = bcx - center.X;
                    float dy = bcy - center.Y;
                    if (dx * dx + dy * dy > reachSq) continue;

                    long sumB = 0, sumG = 0, sumR = 0, cnt = 0;
                    for (int py = py0; py < py1; py++)
                    {
                        int rOff = (py - y0) * stride;
                        for (int px = px0; px < px1; px++)
                        {
                            int off = rOff + (px - x0) * 4;
                            sumB += buf[off];
                            sumG += buf[off + 1];
                            sumR += buf[off + 2];
                            cnt++;
                        }
                    }

                    if (cnt == 0) continue;
                    byte avgB = (byte)(sumB / cnt);
                    byte avgG = (byte)(sumG / cnt);
                    byte avgR = (byte)(sumR / cnt);

                    for (int py = py0; py < py1; py++)
                    {
                        int rOff = (py - y0) * stride;
                        for (int px = px0; px < px1; px++)
                        {
                            int off = rOff + (px - x0) * 4;
                            buf[off] = avgB;
                            buf[off + 1] = avgG;
                            buf[off + 2] = avgR;
                            buf[off + 3] = 255;
                        }
                    }
                }
            }

            Marshal.Copy(buf, 0, data.Scan0, buf.Length);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    /// <summary>
    /// Module 6: Offline connected-component centroid detector for counting discrete objects in an image.
    /// Returns normalized [0..1] object centroids ordered top-to-bottom, left-to-right.
    /// </summary>
    internal static List<PointF> CountObjectsByContrast(Bitmap src)
    {
        var centroids = new List<PointF>();
        if (src == null || src.Width < 16 || src.Height < 16) return centroids;

        const int maxDim = 320;
        double scale = Math.Min(1.0, (double)maxDim / Math.Max(src.Width, src.Height));
        int sw = Math.Max(32, (int)Math.Round(src.Width * scale));
        int sh = Math.Max(32, (int)Math.Round(src.Height * scale));

        using var small = new Bitmap(sw, sh, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(small))
        {
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.DrawImage(src, 0, 0, sw, sh);
        }

        byte[] buf = ExtractBgraBytes(small, out int stride);
        byte[] lum = new byte[sw * sh];
        int[] hist = new int[256];

        long bgB = 0, bgG = 0, bgR = 0, bgCnt = 0;
        for (int y = 0; y < sh; y++)
        {
            int row = y * stride;
            int idxRow = y * sw;
            for (int x = 0; x < sw; x++)
            {
                int off = row + x * 4;
                byte b = buf[off], gCol = buf[off + 1], r = buf[off + 2];
                byte l = (byte)((299 * r + 587 * gCol + 114 * b) / 1000);
                lum[idxRow + x] = l;
                hist[l]++;

                if (x <= 2 || x >= sw - 3 || y <= 2 || y >= sh - 3)
                {
                    bgB += b;
                    bgG += gCol;
                    bgR += r;
                    bgCnt++;
                }
            }
        }

        double avgBgB = (double)bgB / Math.Max(1, bgCnt);
        double avgBgG = (double)bgG / Math.Max(1, bgCnt);
        double avgBgR = (double)bgR / Math.Max(1, bgCnt);
        double bgLum = (299.0 * avgBgR + 587.0 * avgBgG + 114.0 * avgBgB) / 1000.0;

        // Otsu threshold on luminance
        int totalPx = sw * sh;
        double sumAll = 0;
        for (int t = 0; t < 256; t++) sumAll += t * hist[t];
        double sumB = 0, maxVar = -1;
        int wB = 0, otsuT = 128;
        for (int t = 0; t < 256; t++)
        {
            wB += hist[t];
            if (wB == 0) continue;
            int wF = totalPx - wB;
            if (wF == 0) break;
            sumB += t * hist[t];
            double mB = sumB / wB;
            double mF = (sumAll - sumB) / wF;
            double between = (double)wB * wF * (mB - mF) * (mB - mF);
            if (between > maxVar)
            {
                maxVar = between;
                otsuT = t;
            }
        }

        bool[] rawFg = new bool[totalPx];
        for (int y = 1; y < sh - 1; y++)
        {
            int row = y * stride;
            int idxRow = y * sw;
            for (int x = 1; x < sw - 1; x++)
            {
                int off = row + x * 4;
                double colorDist = Math.Abs(buf[off] - avgBgB) + Math.Abs(buf[off + 1] - avgBgG) + Math.Abs(buf[off + 2] - avgBgR);
                byte l = lum[idxRow + x];
                bool lumaFg = bgLum > 128.0
                    ? l < Math.Min(otsuT, bgLum - 26.0)
                    : l > Math.Max(otsuT, bgLum + 26.0);
                rawFg[idxRow + x] = colorDist > 52.0 || lumaFg;
            }
        }

        // Single 3x3 morphological cleanup pass to remove speckles & separate lightly touching edges
        bool[] fg = new bool[totalPx];
        for (int y = 1; y < sh - 1; y++)
        {
            int idxRow = y * sw;
            for (int x = 1; x < sw - 1; x++)
            {
                if (!rawFg[idxRow + x]) continue;
                int nb = 0;
                for (int dy = -1; dy <= 1; dy++)
                {
                    int nRow = (y + dy) * sw;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        if (rawFg[nRow + x + dx]) nb++;
                    }
                }
                fg[idxRow + x] = nb >= 4;
            }
        }

        bool[] visited = new bool[totalPx];
        var queue = new Queue<int>();
        int minArea = Math.Max(14, totalPx / 2400);
        int maxArea = (int)(totalPx * 0.42);

        for (int y = 1; y < sh - 1; y++)
        {
            for (int x = 1; x < sw - 1; x++)
            {
                int start = y * sw + x;
                if (!fg[start] || visited[start]) continue;

                visited[start] = true;
                queue.Enqueue(start);

                long sumX = 0, sumY = 0;
                int area = 0;
                while (queue.Count > 0)
                {
                    int cur = queue.Dequeue();
                    int cx = cur % sw;
                    int cy = cur / sw;
                    sumX += cx;
                    sumY += cy;
                    area++;

                    if (cx + 1 < sw && fg[cur + 1] && !visited[cur + 1]) { visited[cur + 1] = true; queue.Enqueue(cur + 1); }
                    if (cx - 1 >= 0 && fg[cur - 1] && !visited[cur - 1]) { visited[cur - 1] = true; queue.Enqueue(cur - 1); }
                    if (cy + 1 < sh && fg[cur + sw] && !visited[cur + sw]) { visited[cur + sw] = true; queue.Enqueue(cur + sw); }
                    if (cy - 1 >= 0 && fg[cur - sw] && !visited[cur - sw]) { visited[cur - sw] = true; queue.Enqueue(cur - sw); }
                }

                if (area >= minArea && area <= maxArea)
                {
                    float nx = Math.Clamp((float)sumX / area / sw, 0.01f, 0.99f);
                    float ny = Math.Clamp((float)sumY / area / sh, 0.01f, 0.99f);
                    centroids.Add(new PointF(nx, ny));
                }
            }
        }

        centroids.Sort((a, b) =>
        {
            int bandA = (int)Math.Round(a.Y / 0.06f);
            int bandB = (int)Math.Round(b.Y / 0.06f);
            int cmp = bandA.CompareTo(bandB);
            return cmp != 0 ? cmp : a.X.CompareTo(b.X);
        });

        if (centroids.Count > 250)
            centroids.RemoveRange(250, centroids.Count - 250);

        return centroids;
    }

    public static Bitmap DrawOfficialStamp(Bitmap src, string stampLabel)
    {
        var outBmp = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(outBmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.DrawImage(src, 0, 0, src.Width, src.Height);

        int w = outBmp.Width, h = outBmp.Height;
        float radius = Math.Max(55f, Math.Min(w, h) * 0.13f);
        float cx = w - radius * 1.45f;
        float cy = h - radius * 1.45f;

        Color stampColor = Color.FromArgb(220, 38, 38);
        if (string.Equals(stampLabel, "VERIFIED", StringComparison.OrdinalIgnoreCase)) stampColor = Color.FromArgb(0, 137, 108);
        else if (string.Equals(stampLabel, "PAID", StringComparison.OrdinalIgnoreCase)) stampColor = Color.FromArgb(29, 78, 216);

        var state = g.Save();
        g.TranslateTransform(cx, cy);
        g.RotateTransform(-14f);

        using var outerPen = new Pen(stampColor, Math.Max(3f, radius * 0.08f));
        g.DrawEllipse(outerPen, -radius, -radius, radius * 2f, radius * 2f);
        using var innerPen = new Pen(stampColor, Math.Max(1.5f, radius * 0.03f));
        float r2 = radius * 0.86f;
        g.DrawEllipse(innerPen, -r2, -r2, r2 * 2f, r2 * 2f);

        using var brush = new SolidBrush(stampColor);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var mainFont = new Font("Segoe UI", Math.Max(10f, radius * 0.22f), FontStyle.Bold);
        using var subFont = new Font("Segoe UI", Math.Max(8f, radius * 0.13f), FontStyle.Bold);

        g.DrawString("★ camlab ★", subFont, brush, new PointF(0, -radius * 0.42f), sf);
        g.DrawString(stampLabel.ToUpperInvariant(), mainFont, brush, new PointF(0, 0), sf);
        g.DrawString(DateTime.Now.ToString("dd/MM/yyyy"), subFont, brush, new PointF(0, radius * 0.42f), sf);

        g.Restore(state);
        return outBmp;
    }

    public static Bitmap StitchLongImage(IReadOnlyList<Bitmap> pages)
    {
        int targetW = 1080;
        int gap = 16;
        int totalH = gap;
        foreach (var b in pages)
        {
            int sh = (int)Math.Round(b.Height * ((double)targetW / b.Width));
            totalH += sh + gap;
        }
        totalH = Math.Min(totalH, 16000);
        var outBmp = new Bitmap(targetW, Math.Max(100, totalH), PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(outBmp);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.Clear(Color.FromArgb(241, 245, 249));
        int curY = gap;
        foreach (var b in pages)
        {
            int sh = (int)Math.Round(b.Height * ((double)targetW / b.Width));
            if (curY + sh > totalH) break;
            g.DrawImage(b, 12, curY, targetW - 24, sh);
            curY += sh + gap;
        }
        return outBmp;
    }

    public static Bitmap GenerateQrBitmap(string text, int sizePx = 600)
    {
        if (string.IsNullOrWhiteSpace(text)) text = "https://camlab.app";
        using var gen = new QRCoder.QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCoder.QRCodeGenerator.ECCLevel.M);
        var qr = new QRCoder.QRCode(data);
        return qr.GetGraphic(Math.Max(8, sizePx / 33), Color.FromArgb(15, 23, 42), Color.White, true);
    }

    public static Bitmap ComposeCollageSheet(IReadOnlyList<Bitmap> pages)
    {
        int w = 1240, h = 1754;
        var outBmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(outBmp);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.Clear(Color.White);

        int count = Math.Min(4, pages.Count);
        int cols = count <= 2 ? 1 : 2;
        int rows = count == 1 ? 1 : 2;
        float pad = 40f;
        float cellW = (w - pad * (cols + 1)) / cols;
        float cellH = (h - pad * (rows + 1)) / rows;
        using var border = new Pen(Color.FromArgb(203, 213, 225), 2f);

        for (int i = 0; i < count; i++)
        {
            var b = pages[i];
            int col = i % cols;
            int row = i / cols;
            float rx = pad + col * (cellW + pad);
            float ry = pad + row * (cellH + pad);
            float sc = Math.Min(cellW / b.Width, cellH / b.Height);
            float dw = b.Width * sc, dh = b.Height * sc;
            g.DrawImage(b, rx + (cellW - dw) / 2f, ry + (cellH - dh) / 2f, dw, dh);
            g.DrawRectangle(border, rx, ry, cellW, cellH);
        }
        return outBmp;
    }

    /// <summary>
    /// Automatically detects document / ID card boundaries against surrounding background and crops cleanly.
    /// </summary>
    public static Bitmap AutoCropDocument(Bitmap src)
    {
        int w = src.Width, h = src.Height;
        if (w < 60 || h < 60) return new Bitmap(src);

        int sw = Math.Min(300, w);
        int sh = Math.Max(40, (int)Math.Round(h * ((double)sw / w)));
        using var small = new Bitmap(sw, sh, PixelFormat.Format32bppArgb);
        using (var gs = Graphics.FromImage(small))
        {
            gs.InterpolationMode = InterpolationMode.Bilinear;
            gs.DrawImage(src, 0, 0, sw, sh);
        }

        byte[] buf = ExtractBgraBytes(small, out int stride);

        // Sample outer border average color
        long sumB = 0, sumG = 0, sumR = 0, cnt = 0;
        for (int x = 0; x < sw; x += 2)
        {
            int oTop = x * 4;
            int oBot = (sh - 1) * stride + x * 4;
            sumB += buf[oTop] + buf[oBot];
            sumG += buf[oTop + 1] + buf[oBot + 1];
            sumR += buf[oTop + 2] + buf[oBot + 2];
            cnt += 2;
        }
        for (int y = 0; y < sh; y += 2)
        {
            int oL = y * stride;
            int oR = y * stride + (sw - 1) * 4;
            sumB += buf[oL] + buf[oR];
            sumG += buf[oL + 1] + buf[oR + 1];
            sumR += buf[oL + 2] + buf[oR + 2];
            cnt += 2;
        }
        double bgB = (double)sumB / Math.Max(1, cnt);
        double bgG = (double)sumG / Math.Max(1, cnt);
        double bgR = (double)sumR / Math.Max(1, cnt);

        int minX = sw, minY = sh, maxX = 0, maxY = 0, hits = 0;
        for (int y = 2; y < sh - 2; y++)
        {
            for (int x = 2; x < sw - 2; x++)
            {
                int off = y * stride + x * 4;
                double d = Math.Abs(buf[off] - bgB) + Math.Abs(buf[off + 1] - bgG) + Math.Abs(buf[off + 2] - bgR);
                int lum = (299 * buf[off + 2] + 587 * buf[off + 1] + 114 * buf[off]) / 1000;
                if (d > 48 || lum > 185)
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                    hits++;
                }
            }
        }

        if (hits < (sw * sh) / 16 || (maxX - minX) < sw / 4 || (maxY - minY) < sh / 4)
        {
            // Fallback: gentle 3% edge trim
            int trimX = Math.Max(2, (int)(w * 0.025));
            int trimY = Math.Max(2, (int)(h * 0.025));
            var fallbackRect = new Rectangle(trimX, trimY, w - trimX * 2, h - trimY * 2);
            return src.Clone(fallbackRect, PixelFormat.Format32bppArgb);
        }

        double scaleX = (double)w / sw;
        double scaleY = (double)h / sh;
        int padX = Math.Max(4, (int)(w * 0.01));
        int padY = Math.Max(4, (int)(h * 0.01));
        int rx1 = Math.Clamp((int)(minX * scaleX) - padX, 0, w - 20);
        int ry1 = Math.Clamp((int)(minY * scaleY) - padY, 0, h - 20);
        int rx2 = Math.Clamp((int)(maxX * scaleX) + padX, rx1 + 20, w);
        int ry2 = Math.Clamp((int)(maxY * scaleY) + padY, ry1 + 20, h);

        return src.Clone(new Rectangle(rx1, ry1, rx2 - rx1, ry2 - ry1), PixelFormat.Format32bppArgb);
    }

    /// <summary>
    /// Composes Front and Back of an ID Card onto an A4 sheet (1240x1754 px) with borders and cut marks.
    /// </summary>
    public static Bitmap ComposeIdCardSheet(Bitmap? frontBmp, Bitmap? backBmp)
    {
        int sheetW = 1240, sheetH = 1754;
        float margin = 60f, gap = 45f;
        float cardAreaW = sheetW - margin * 2f;
        float cardH = (sheetH - margin * 2f - gap - 40f) / 2f;

        var sheet = new Bitmap(sheetW, sheetH, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(sheet);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.Clear(Color.White);

        using var borderPen = new Pen(Color.FromArgb(203, 213, 225), 2f) { DashStyle = DashStyle.Dash };
        using var labelFont = new Font("Segoe UI", 18f, FontStyle.Bold);
        using var labelBrush = new SolidBrush(Color.FromArgb(100, 116, 139));

        // Front slot (top half)
        var frontRect = new RectangleF(margin, margin, cardAreaW, cardH);
        if (frontBmp != null)
        {
            float sc = Math.Min(cardAreaW / frontBmp.Width, cardH / frontBmp.Height);
            float dw = frontBmp.Width * sc, dh = frontBmp.Height * sc;
            g.DrawImage(frontBmp, frontRect.Left + (cardAreaW - dw) / 2f, frontRect.Top + (cardH - dh) / 2f, dw, dh);
        }
        else
        {
            g.DrawString("📷 সামনের দিক (Front Side) এখানে যুক্ত হবে", labelFont, labelBrush, margin + 30f, margin + cardH / 2f - 15f);
        }
        g.DrawRectangle(borderPen, frontRect.X, frontRect.Y, frontRect.Width, frontRect.Height);

        // Back slot (bottom half)
        var backRect = new RectangleF(margin, margin + cardH + gap, cardAreaW, cardH);
        if (backBmp != null)
        {
            float sc = Math.Min(cardAreaW / backBmp.Width, cardH / backBmp.Height);
            float dw = backBmp.Width * sc, dh = backBmp.Height * sc;
            g.DrawImage(backBmp, backRect.Left + (cardAreaW - dw) / 2f, backRect.Top + (cardH - dh) / 2f, dw, dh);
        }
        else
        {
            g.DrawString("📷 পেছনের দিক (Back Side) এখানে যুক্ত হবে", labelFont, labelBrush, margin + 30f, backRect.Top + cardH / 2f - 15f);
        }
        g.DrawRectangle(borderPen, backRect.X, backRect.Y, backRect.Width, backRect.Height);

        using var footerFont = new Font("Segoe UI", 12f, FontStyle.Bold);
        g.DrawString("camlab ID Card Studio (2-Side A4 Print Ready • 210×297 mm)", footerFont, labelBrush, margin, sheetH - 42f);
        return sheet;
    }

    /// <summary>
    /// Applies text watermark (Diagonal tiled / Center / Corner) and freehand signature onto a document/image.
    /// </summary>
    public static Bitmap ApplyWatermarkAndSignature(
        Bitmap src,
        string wmText,
        int placement,
        Color wmColor,
        int opacityPct,
        int fontSizePt,
        IReadOnlyList<PointF[]>? signatureStrokes,
        Color sigColor)
    {
        var result = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(result);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(src, 0, 0, src.Width, src.Height);

        int w = result.Width, h = result.Height;
        float scale = Math.Max(0.6f, Math.Min(w, h) / 600f);

        if (!string.IsNullOrWhiteSpace(wmText))
        {
            int alpha = Math.Clamp((int)Math.Round(opacityPct / 100f * 255f), 10, 255);
            using var brush = new SolidBrush(Color.FromArgb(alpha, wmColor.R, wmColor.G, wmColor.B));
            using var font = new Font("Segoe UI", Math.Max(12f, fontSizePt * scale), FontStyle.Bold);
            SizeF textSize = g.MeasureString(wmText, font);

            if (placement == 0)
            {
                // Diagonal tiled
                var state = g.Save();
                g.TranslateTransform(w / 2f, h / 2f);
                g.RotateTransform(-35f);
                g.TranslateTransform(-w / 2f, -h / 2f);

                float stepX = Math.Max(140f, textSize.Width * 1.45f);
                float stepY = Math.Max(90f, textSize.Height * 2.8f);
                for (float fy = -h * 0.5f; fy < h * 1.5f; fy += stepY)
                {
                    for (float fx = -w * 0.5f; fx < w * 1.5f; fx += stepX)
                    {
                        g.DrawString(wmText, font, brush, fx, fy);
                    }
                }
                g.Restore(state);
            }
            else if (placement == 1)
            {
                // Center single
                g.DrawString(wmText, font, brush, (w - textSize.Width) / 2f, (h - textSize.Height) / 2f);
            }
            else
            {
                // Bottom-right corner
                float margin = 24f * scale;
                g.DrawString(wmText, font, brush, w - textSize.Width - margin, h - textSize.Height - margin);
            }
        }

        // Draw freehand signature in bottom-right signature box if strokes exist
        if (signatureStrokes != null && signatureStrokes.Count > 0)
        {
            float sigW = w * 0.28f;
            float sigH = sigW * 0.45f;
            float sigX = w - sigW - 28f * scale;
            float sigY = h - sigH - 28f * scale;

            using var sigPen = new Pen(sigColor, Math.Max(2.5f, 3.2f * scale))
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };

            foreach (var stroke in signatureStrokes)
            {
                if (stroke.Length == 0) continue;
                var pts = stroke.Select(p => new PointF(sigX + p.X * sigW, sigY + p.Y * sigH)).ToArray();
                if (pts.Length > 1) g.DrawLines(sigPen, pts);
                else
                {
                    using var dot = new SolidBrush(sigColor);
                    g.FillEllipse(dot, pts[0].X - sigPen.Width / 2, pts[0].Y - sigPen.Width / 2, sigPen.Width, sigPen.Width);
                }
            }
        }

        return result;
    }

    private static readonly object _tessLock = new();
    private static string? _tessDataDir;

    internal static string? EnsureOfflineTessDataDir()
    {
        lock (_tessLock)
        {
            if (_tessDataDir != null && System.IO.File.Exists(System.IO.Path.Combine(_tessDataDir, "ben.traineddata")))
                return _tessDataDir;
            try
            {
                string dir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "camlab", "tessdata");
                System.IO.Directory.CreateDirectory(dir);

                var asm = typeof(NativeEngine).Assembly;
                string[] langs = { "ben.traineddata", "eng.traineddata" };
                bool anyExtracted = false;
                foreach (var name in langs)
                {
                    string target = System.IO.Path.Combine(dir, name);
                    if (!System.IO.File.Exists(target) || new System.IO.FileInfo(target).Length < 50_000)
                    {
                        using var stream = asm.GetManifestResourceStream("CamLabDesktop.tessdata." + name);
                        if (stream != null)
                        {
                            using var fs = System.IO.File.Create(target);
                            stream.CopyTo(fs);
                            anyExtracted = true;
                        }
                    }
                    else
                    {
                        anyExtracted = true;
                    }
                }
                if (anyExtracted && System.IO.File.Exists(System.IO.Path.Combine(dir, "eng.traineddata")))
                {
                    _tessDataDir = dir;
                    return dir;
                }
            }
            catch { }
            return null;
        }
    }

    /// <summary>
    /// Offline Bengali + English Neural OCR (bundled Tesseract 5.2 ben+eng LSTM)
    /// with automatic Windows WinRT OcrEngine fallback.
    /// </summary>
    public static string ExtractTextOcrOffline(Bitmap bmp)
    {
        string tempPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "camlab_ocr_" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            bmp.Save(tempPath, ImageFormat.Png);

            // Primary: 100% Offline Bundled Tesseract 5.2 (Bengali + English)
            try
            {
                string? tessDir = EnsureOfflineTessDataDir();
                if (!string.IsNullOrEmpty(tessDir))
                {
                    bool hasBen = System.IO.File.Exists(System.IO.Path.Combine(tessDir, "ben.traineddata"));
                    string langSpec = hasBen ? "ben+eng" : "eng";
                    using var engine = new Tesseract.TesseractEngine(tessDir, langSpec, Tesseract.EngineMode.Default);
                    using var pix = Tesseract.Pix.LoadFromFile(tempPath);
                    using var page = engine.Process(pix);
                    string tessText = (page.GetText() ?? string.Empty).Trim();
                    if (tessText.Length > 0)
                        return tessText;
                }
            }
            catch { }

            string psScript = $@"
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Storage.StorageFile, Windows.Storage, ContentType=WindowsRuntime]
$null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType=WindowsRuntime]
$null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Foundation, ContentType=WindowsRuntime]
$asTaskGeneric = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {{ $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' }})[0]
Function Await($WinRtTask, $ResultType) {{
    $asTask = $asTaskGeneric.MakeGenericMethod($ResultType)
    $netTask = $asTask.Invoke($null, @($WinRtTask))
    $netTask.Wait(-1) | Out-Null
    $netTask.Result
}}
$file = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync('{tempPath.Replace("'", "''")}')) ([Windows.Storage.StorageFile])
$stream = Await ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
$decoder = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
$softBmp = Await ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
$engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
if ($null -eq $engine) {{ $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage((New-Object Windows.Globalization.Language('en-US'))) }}
$res = Await ($engine.RecognizeAsync($softBmp)) ([Windows.Media.Ocr.OcrResult])
foreach ($line in $res.Lines) {{ Write-Output $line.Text }}
$stream.Dispose()
";
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command -",
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8
            };
            using var proc = System.Diagnostics.Process.Start(psi);
            if (proc != null)
            {
                proc.StandardInput.WriteLine(psScript);
                proc.StandardInput.Close();
                string output = proc.StandardOutput.ReadToEnd().Trim();
                proc.WaitForExit(12000);
                if (!string.IsNullOrWhiteSpace(output))
                    return output;
            }
        }
        catch { }
        finally
        {
            try { if (System.IO.File.Exists(tempPath)) System.IO.File.Delete(tempPath); } catch { }
        }

        return string.Empty;
    }

    private static byte[] ExtractBgraBytes(Bitmap bmp, out int stride)
    {
        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        stride = data.Stride;
        byte[] bytes = new byte[stride * bmp.Height];
        Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        bmp.UnlockBits(data);
        return bytes;
    }

    private static void WriteBgraBytes(Bitmap bmp, byte[] bytes)
    {
        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        BitmapData data = bmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        Marshal.Copy(bytes, 0, data.Scan0, bytes.Length);
        bmp.UnlockBits(data);
    }
}

