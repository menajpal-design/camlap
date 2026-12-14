using System.Drawing;

namespace CamLabDesktop;

/// <summary>Conservative, non-learned color key confined to unprotected border-connected pixels.</summary>
internal static class ProtectedPassportBackdrop
{
    internal const int MaxEdge = 1600, MaxPoints = 48, MaxPixels = MaxEdge * MaxEdge;
    private const int Tolerance = 16;

    internal static byte[]? CreateCutout(byte[] source, int width, int height, IReadOnlyList<Point> outline, out int removed)
    {
        removed = 0;
        if (width is < 32 or > MaxEdge || height is < 32 or > MaxEdge ||
            source.LongLength != (long)width * height * 4 || outline.Count is < 3 or > MaxPoints ||
            outline.Any(p => p.X < 0 || p.X >= width || p.Y < 0 || p.Y >= height) || !IsSimple(outline))
            throw new ArgumentException("Draw one closed outline around the entire head, hair and clothing (3–48 points).");

        int count = width * height;
        var protectedPixels = new bool[count];
        int protectedCount = 0;
        var crossings = new List<double>(outline.Count);
        for (int y = 0; y < height; y++)
        {
            crossings.Clear();
            for (int i = 0; i < outline.Count; i++)
            {
                Point a = outline[i], b = outline[(i + 1) % outline.Count];
                if ((a.Y > y + .5) == (b.Y > y + .5)) continue;
                crossings.Add(a.X + (y + .5 - a.Y) * (b.X - a.X) / (b.Y - a.Y));
            }
            crossings.Sort();
            for (int k = 0; k + 1 < crossings.Count; k += 2)
            {
                int left = Math.Clamp((int)Math.Floor(crossings[k]) - 2, 0, width - 1);
                int right = Math.Clamp((int)Math.Ceiling(crossings[k + 1]) + 2, 0, width - 1);
                for (int x = left; x <= right; x++)
                {
                    int p = y * width + x;
                    if (!protectedPixels[p]) { protectedPixels[p] = true; protectedCount++; }
                }
            }
        }
        if (protectedCount < .08 * count || protectedCount > .90 * count ||
            !protectedPixels[(height / 2) * width + width / 2])
            return null; // Require a substantial protection outline including the portrait center.
        // Close the protection area over the exact clicked outline, including horizontal edges at vertices.
        for (int i = 0; i < outline.Count; i++)
        {
            Point a = outline[i], b = outline[(i + 1) % outline.Count];
            int steps = Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
            for (int j = 0; j <= steps; j++)
            {
                double t = steps == 0 ? 0 : (double)j / steps;
                int x = (int)Math.Round(a.X + (b.X - a.X) * t), y = (int)Math.Round(a.Y + (b.Y - a.Y) * t);
                for (int dy = Math.Max(0, y - 2); dy <= Math.Min(height - 1, y + 2); dy++)
                for (int dx = Math.Max(0, x - 2); dx <= Math.Min(width - 1, x + 2); dx++)
                    protectedPixels[dy * width + dx] = true;
            }
        }

        // Sample the uncropped top border, not subject colors. Refuse mixed/gradient/transparent backdrops.
        var bHist = new int[256]; var gHist = new int[256]; var rHist = new int[256];
        int topCount = 0;
        int topRows = Math.Clamp(height / 20, 2, 30);
        for (int y = 0; y < topRows; y += 2)
        for (int x = 0; x < width; x += 3)
        {
            int p = y * width + x, i = 4 * p;
            if (protectedPixels[p] || source[i + 3] != 255) return null;
            bHist[source[i]]++; gHist[source[i + 1]]++; rHist[source[i + 2]]++;
            topCount++;
        }
        static int Median(int[] hist, int n)
        {
            int sum = 0;
            for (int k = 0; k < hist.Length; k++) { sum += hist[k]; if (sum * 2 >= n) return k; }
            return 0;
        }
        int bgB = Median(bHist, topCount), bgG = Median(gHist, topCount), bgR = Median(rHist, topCount);
        bool Candidate(int p)
        {
            int i = 4 * p;
            return !protectedPixels[p] && source[i + 3] == 255 &&
                Math.Abs(source[i] - bgB) <= Tolerance && Math.Abs(source[i + 1] - bgG) <= Tolerance &&
                Math.Abs(source[i + 2] - bgR) <= Tolerance;
        }
        int uniform = 0;
        for (int y = 0; y < topRows; y += 2)
        for (int x = 0; x < width; x += 3)
            if (Candidate(y * width + x)) uniform++;
        if (uniform * 100 < topCount * 92) return null;

        var visit = new bool[count];
        var queue = new int[count];
        int tail = 0;
        void Add(int p)
        {
            if (visit[p] || !Candidate(p)) return;
            visit[p] = true;
            queue[tail++] = p;
        }
        for (int x = 0; x < width; x++) { Add(x); Add((height - 1) * width + x); }
        for (int y = 1; y < height - 1; y++) { Add(y * width); Add(y * width + width - 1); }
        for (int head = 0; head < tail; head++)
        {
            int p = queue[head], x = p % width;
            if (x > 0) Add(p - 1);
            if (x < width - 1) Add(p + 1);
            if (p >= width) Add(p - width);
            if (p < count - width) Add(p + width);
        }
        if (tail < .08 * count || tail > .85 * count) return null;
        var output = (byte[])source.Clone();
        for (int i = 0; i < tail; i++) output[queue[i] * 4 + 3] = 0;
        removed = tail;
        return output;
    }

    private static bool IsSimple(IReadOnlyList<Point> p)
    {
        static int Cross(Point a, Point b, Point c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        static bool Between(Point a, Point b, Point c) => c.X >= Math.Min(a.X, b.X) && c.X <= Math.Max(a.X, b.X) &&
            c.Y >= Math.Min(a.Y, b.Y) && c.Y <= Math.Max(a.Y, b.Y);
        for (int i = 0; i < p.Count; i++)
        {
            Point a = p[i], b = p[(i + 1) % p.Count];
            if (a == b) return false;
            for (int j = i + 2; j < p.Count && !(i == 0 && j == p.Count - 1); j++)
            {
                Point c = p[j], d = p[(j + 1) % p.Count];
                int abC = Cross(a, b, c), abD = Cross(a, b, d), cdA = Cross(c, d, a), cdB = Cross(c, d, b);
                if ((abC == 0 && Between(a, b, c)) || (abD == 0 && Between(a, b, d)) ||
                    (cdA == 0 && Between(c, d, a)) || (cdB == 0 && Between(c, d, b)) ||
                    (Math.Sign(abC) * Math.Sign(abD) < 0 && Math.Sign(cdA) * Math.Sign(cdB) < 0))
                    return false;
            }
        }
        return true;
    }
}
