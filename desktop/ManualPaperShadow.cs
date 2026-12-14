namespace CamLabDesktop;

/// <summary>Conservative illumination-only correction of one explicitly selected BGRA8 rectangle.</summary>
internal static class ManualPaperShadow
{
    internal const int MinEdge = 16, MaxRegionPixels = 2_000_000, MaxImagePixels = 12_000_000;
    internal readonly record struct Region(int X, int Y, int Width, int Height);

    internal static bool ValidSize(int width, int height) =>
        width >= MinEdge && height >= MinEdge && (long)width * height <= MaxRegionPixels;

    internal static Region FromPercent(int imageWidth, int imageHeight, decimal left, decimal top, decimal right, decimal bottom)
    {
        if (imageWidth <= 0 || imageHeight <= 0 || left < 0 || top < 0 || right > 100 || bottom > 100 || right <= left || bottom <= top)
            throw new ArgumentException("Select a rectangle inside the source image.");
        int x = (int)Math.Round(imageWidth * left / 100), y = (int)Math.Round(imageHeight * top / 100);
        int x2 = (int)Math.Round(imageWidth * right / 100), y2 = (int)Math.Round(imageHeight * bottom / 100);
        return new(x, y, x2 - x, y2 - y);
    }

    internal static byte[]? Lift(byte[] source, int width, int height, out int changed)
    {
        changed = 0;
        if (!ValidSize(width, height) || source.LongLength != (long)width * height * 4)
            throw new ArgumentException("Select a region at least 16 × 16 pixels and no larger than 2 megapixels.");
        static byte Low(byte[] data, int i) => Math.Min(data[i], Math.Min(data[i + 1], data[i + 2]));
        static byte High(byte[] data, int i) => Math.Max(data[i], Math.Max(data[i + 1], data[i + 2]));
        bool Candidate(int i) =>
            source[i + 3] == 255 && Low(source, i) >= 165 && High(source, i) <= 238 && High(source, i) - Low(source, i) <= 10;
        bool Close(int i, int j) =>
            Math.Abs(source[i] - source[j]) <= 7 && Math.Abs(source[i + 1] - source[j + 1]) <= 7 &&
            Math.Abs(source[i + 2] - source[j + 2]) <= 7;
        int samples = 0, eligible = 0, stride = width * 4;
        // Measure all pixels so a periodic texture cannot hide in the sampling lattice.
        for (int i = 0; i < source.Length; i += 4)
        {
            samples++;
            if (Candidate(i)) eligible++;
        }
        if (eligible * 100 < samples * 55) return null;

        var result = (byte[])source.Clone();
        int feather = Math.Clamp((int)(Math.Min(width, height) * .12), 3, 14);
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int i = y * stride + x * 4;
            if (!Candidate(i)) continue;
            int lo = Low(source, i), hi = High(source, i);
            int edge = Math.Min(Math.Min(x, width - 1 - x), Math.Min(y, height - 1 - y));
            if (edge == 0) continue;
            bool flat = false;
            if (edge >= 2)
            {
                int a = i - 8, b = i + 8, c = i - 2 * stride, d = i + 2 * stride;
                // Protect pencil/halftones that are dimmer than nearby paper, not just near-black ink.
                // Neighbors only veto or reduce gain: no copying, filling, or hidden text recovery.
                if (Low(source, a) >= lo + 10 || Low(source, b) >= lo + 10 ||
                    Low(source, c) >= lo + 10 || Low(source, d) >= lo + 10) continue;
                flat = Close(i, a) && Close(i, b) && Close(i, c) && Close(i, d);
            }
            double falloff = Math.Min(1d, (double)edge / feather);
            double protection = Math.Min(1d, (lo - 165) / (flat ? 14d : 22d));
            int gain = (int)Math.Round(Math.Min(36d, (246 - hi) * .72) * falloff * protection);
            if (gain <= 0) continue;
            result[i] += (byte)gain; result[i + 1] += (byte)gain; result[i + 2] += (byte)gain;
            changed++;
        }
        return changed == 0 ? null : result;
    }
}
