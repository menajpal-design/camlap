namespace CamLabDesktop;

/// <summary>
/// Local paper illumination model, ported from Cam Lab's Android DocumentWhitening.
/// The core deliberately has no GDI, model downloads or platform-specific dependencies.
/// </summary>
internal sealed class DocumentWhitening
{
    private const int GridLongEdge = 34;
    internal const int SampleLongEdge = 680;
    private readonly int _cols;
    private readonly int _rows;
    private readonly int[] _paper;

    private DocumentWhitening(int cols, int rows, int[] paper)
    {
        _cols = cols;
        _rows = rows;
        _paper = paper;
    }

    internal static (int Width, int Height) GetSampleSize(int width, int height)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        double scale = Math.Min(1d, (double)SampleLongEdge / Math.Max(width, height));
        return (Math.Max(1, NearestInt(width * scale)), Math.Max(1, NearestInt(height * scale)));
    }

    internal static DocumentWhitening Estimate(ReadOnlySpan<int> pixels, int width, int height)
    {
        if (width <= 0 || height <= 0 || (long)width * height != pixels.Length)
            throw new ArgumentException("Invalid document whitening sample.", nameof(pixels));

        double tile = Math.Max(8d, Math.Max(width, height) / (double)GridLongEdge);
        int cols = Math.Max(1, NearestInt(width / tile)), rows = Math.Max(1, NearestInt(height / tile));
        var estimates = new int[rows * cols];
        Span<int> histogram = stackalloc int[256];
        Span<int> global = stackalloc int[256];
        global.Clear();
        int opaqueSamples = 0;
        for (int gy = 0; gy < rows; gy++)
        {
            for (int gx = 0; gx < cols; gx++)
            {
                histogram.Clear();
                int x0 = gx * width / cols, x1 = (gx + 1) * width / cols;
                int y0 = gy * height / rows, y1 = (gy + 1) * height / rows;
                int count = 0;
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++)
                    {
                        int pixel = pixels[y * width + x];
                        // Fully transparent pixels are padding, not dark paper.
                        if ((uint)pixel >> 24 == 0) continue;
                        int bright = Luma(pixel);
                        histogram[bright]++;
                        global[bright]++;
                        count++;
                    }
                opaqueSamples += count;
                estimates[gy * cols + gx] = count == 0 ? -1 : Percentile(histogram, count, 82);
            }
        }

        int pageLevel = opaqueSamples > 0 ? Percentile(global, opaqueSamples, 82) : 255;
        int floor = Math.Max(70, pageLevel * 41 / 100);
        for (int i = 0; i < estimates.Length; i++)
            if (estimates[i] < 0) estimates[i] = pageLevel;
        var smoothed = new int[estimates.Length];
        for (int gy = 0; gy < rows; gy++)
        {
            for (int gx = 0; gx < cols; gx++)
            {
                int center = estimates[gy * cols + gx];
                if (center < floor)
                {
                    // Avoid treating very dark illustrations or large type as shaded paper.
                    smoothed[gy * cols + gx] = Math.Max(floor, Math.Min(pageLevel, center + 70));
                    continue;
                }
                int total = center * 4, weight = 4, tolerance = Math.Max(13, center / 11);
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = gx + dx, y = gy + dy;
                        if ((dx == 0 && dy == 0) || x < 0 || x >= cols || y < 0 || y >= rows) continue;
                        int neighbor = estimates[y * cols + x];
                        if (Math.Abs(neighbor - center) > tolerance) continue;
                        total += neighbor;
                        weight++;
                    }
                smoothed[gy * cols + gx] = total / weight;
            }
        }
        return new DocumentWhitening(cols, rows, smoothed);
    }

    internal void ApplyRow(Span<int> argb, int row, int height, bool soft, int brightness = 0, int contrast = 0)
    {
        if (height <= 0 || row < 0 || row >= height)
            throw new ArgumentOutOfRangeException(nameof(row));

        double v = Math.Clamp((row + 0.5d) * _rows / height - 0.5d, 0d, _rows - 1d);
        int iy = (int)v, otherY = Math.Min(_rows - 1, iy + 1), wy = (int)((v - iy) * 256d);
        bool hasManual = brightness != 0 || contrast != 0;
        // Same unit/neutral point as the existing Windows sliders, on top of the corrected base.
        float multiplier = Math.Clamp(1f + contrast / 100f, 0.35f, 3.2f);
        float offset = (0.5f - 0.5f * multiplier + brightness / 120f) * 255f;
        for (int x = 0; x < argb.Length; x++)
        {
            int pixel = argb[x];
            if ((uint)pixel >> 24 == 0) continue;
            double u = Math.Clamp((x + 0.5d) * _cols / argb.Length - 0.5d, 0d, _cols - 1d);
            int ix = (int)u, otherX = Math.Min(_cols - 1, ix + 1), wx = (int)((u - ix) * 256d);
            int top = Mix(_paper[iy * _cols + ix], _paper[iy * _cols + otherX], wx);
            int bottom = Mix(_paper[otherY * _cols + ix], _paper[otherY * _cols + otherX], wx);
            int estimate = Mix(top, bottom, wy);

            int red = (pixel >> 16) & 255, green = (pixel >> 8) & 255, blue = pixel & 255;
            int luma = Luma(pixel);
            int max = Math.Max(red, Math.Max(green, blue)), min = Math.Min(red, Math.Min(green, blue));
            int saturation = max - min;
            // A mixed tile at a hard shadow often estimates the lit side. Match nearby shaded paper
            // only for neutral pixels within a narrow luminance band, not normal dark text.
            if (estimate - luma >= 35 && saturation < 25 && luma >= 70)
            {
                int best = 9, match = estimate;
                for (int gy = Math.Max(0, iy - 1); gy <= Math.Min(_rows - 1, otherY + 1); gy++)
                    for (int gx = Math.Max(0, ix - 1); gx <= Math.Min(_cols - 1, otherX + 1); gx++)
                    {
                        int candidate = _paper[gy * _cols + gx];
                        int difference = Math.Abs(luma - candidate);
                        if (difference < best && estimate - candidate >= 28)
                        {
                            best = difference;
                            match = candidate;
                        }
                    }
                estimate = match;
            }

            int whitePoint = Math.Max(65, estimate - Math.Max(6, estimate / (soft ? 34 : 19)));
            int tone = Math.Min(255, (luma * 255 + whitePoint / 2) / whitePoint);
            if (!soft) tone -= tone * (255 - tone) / 890; // preserve contrast in faint strokes
            int chroma = saturation - (18 + luma / 14);
            int keep = Math.Clamp(chroma * 12, 0, 256);
            int lift = (tone - luma) * (max > 219 ? 23 : 43) / 100;
            int rr = Mix(tone, Clamp(red + lift), keep);
            int gg = Mix(tone, Clamp(green + lift), keep);
            int bb = Mix(tone, Clamp(blue + lift), keep);
            if (hasManual)
            {
                rr = Clamp(NearestInt(rr * multiplier + offset));
                gg = Clamp(NearestInt(gg * multiplier + offset));
                bb = Clamp(NearestInt(bb * multiplier + offset));
            }
            argb[x] = (pixel & unchecked((int)0xff000000)) | rr << 16 | gg << 8 | bb;
        }
    }

    private static int Percentile(ReadOnlySpan<int> histogram, int count, int percent)
    {
        long target = ((long)count * percent + 99) / 100;
        for (int i = 0; i < histogram.Length; i++)
        {
            target -= histogram[i];
            if (target <= 0) return i;
        }
        return 255;
    }

    private static int NearestInt(double value) => (int)Math.Floor(value + 0.5d);
    private static int Mix(int lo, int hi, int weight) => (lo * (256 - weight) + hi * weight + 128) >> 8;
    private static int Clamp(int value) => Math.Clamp(value, 0, 255);
    private static int Luma(int pixel) => (((pixel >> 16) & 255) * 77 +
        ((pixel >> 8) & 255) * 150 + (pixel & 255) * 29 + 128) >> 8;
}
