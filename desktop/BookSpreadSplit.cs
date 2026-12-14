namespace CamLabDesktop;

/// <summary>A straight editable gutter. Source rows are only partitioned, never warped.</summary>
internal sealed class BookSpreadSplit
{
    internal int Width { get; }
    internal int Height { get; }
    internal int FirstWidth { get; }
    internal int SecondWidth { get; }
    private readonly int _top, _bottom;

    internal BookSpreadSplit(int width, int height, decimal top, decimal bottom)
    {
        if (width < 2 || height < 2 || top is < 10 or > 90 || bottom is < 10 or > 90)
            throw new ArgumentException("A gutter must stay between 10% and 90% of the spread.");
        Width = width; Height = height;
        _top = Position(top); _bottom = Position(bottom);
        FirstWidth = Math.Max(_top, _bottom);
        SecondWidth = Width - Math.Min(_top, _bottom);
    }

    private int Position(decimal pct) => Math.Clamp((int)Math.Round(Width * pct / 100), 1, Width - 1);
    internal int Cut(int row) => (int)Math.Round(_top + (_bottom - _top) * (double)row / (Height - 1));

    internal void PartitionRow(int row, ReadOnlySpan<byte> source, Span<byte> first, Span<byte> second, int bytesPerPixel)
    {
        int cut = Cut(row) * bytesPerPixel;
        first.Fill(255); second.Fill(255);
        source[..cut].CopyTo(first);
        source[cut..].CopyTo(second[(second.Length - source.Length + cut)..]);
    }

    internal static decimal? SuggestVerticalGutter(int width, int height, ReadOnlySpan<byte> gray)
    {
        if (width < 50 || height < 30 || gray.Length != width * height) return null;
        int y0 = height / 10, y1 = height - y0;
        int radius = Math.Max(1, width / 120), neighbor = Math.Max(5, width / 25);
        var scores = new int[width];
        for (int x = width / 4; x < width * 3 / 4; x++)
        {
            for (int y = y0; y < y1; y++)
            {
                int i = y * width + x;
                int ink = (gray[i - radius] + gray[i] + gray[i + radius]) / 3;
                if (ink <= 155 && Math.Min(gray[i - neighbor], gray[i + neighbor]) - ink >= 40) scores[x]++;
            }
        }
        int peak = scores.Max();
        if (peak * 100 < (y1 - y0) * 65) return null;
        int best = Array.IndexOf(scores, peak), min = best, max = best;
        while (min > 0 && scores[min - 1] * 10 >= peak * 7) min--;
        while (max < width - 1 && scores[max + 1] * 10 >= peak * 7) max++;
        for (int x = 0; x < scores.Length; x++)
            if ((x < min - radius || x > max + radius) && scores[x] * 100 >= peak * 85) return null;
        if (max - min > width / 12) return null;
        return Math.Round((min + max) * 50m / width, 1);
    }
}
