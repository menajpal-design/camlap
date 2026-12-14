namespace CamLabDesktop;

internal readonly record struct TableCellBounds(int X, int Y, int Width, int Height);

/// <summary>Proof of a fully ruled, axis-aligned rectangular grid; no inference beyond visible lines.</summary>
internal sealed class RuledTableGrid
{
    internal const int MaxCells = 240;
    private const int MaxRows = 24, MaxColumns = 16, MaxPixels = 4_000_000;
    private readonly Line[] _horizontal, _vertical;
    internal int RowCount => _horizontal.Length - 1;
    internal int ColumnCount => _vertical.Length - 1;
    internal byte DarkThreshold { get; }

    private readonly record struct Line(int Center, int Before, int After, int Start, int End);

    private RuledTableGrid(Line[] horizontal, Line[] vertical, byte darkThreshold)
    {
        _horizontal = horizontal;
        _vertical = vertical;
        DarkThreshold = darkThreshold;
    }

    internal TableCellBounds Cell(int row, int col)
    {
        if ((uint)row >= (uint)RowCount || (uint)col >= (uint)ColumnCount)
            throw new ArgumentOutOfRangeException(nameof(row));
        int left = _vertical[col].After + 3, right = _vertical[col + 1].Before - 2;
        int top = _horizontal[row].After + 3, bottom = _horizontal[row + 1].Before - 2;
        return new TableCellBounds(left, top, right - left, bottom - top);
    }

    internal static RuledTableGrid? Detect(ReadOnlySpan<byte> luma, int width, int height)
    {
        if (width <= 0 || height <= 0 || (long)width * height != luma.Length)
            throw new ArgumentException("Invalid table raster.", nameof(luma));
        if (width < 96 || height < 72 || luma.Length > MaxPixels) return null;

        int white = WhitePoint(luma);
        if (white < 130) return null; // a badly underexposed crop cannot safely establish a table
        byte threshold = (byte)Math.Clamp(white - 61, 59, 160);
        var rows = Scan(luma, width, height, true, threshold);
        var cols = Scan(luma, width, height, false, threshold);
        if (rows.Length < 3 || cols.Length < 3 || rows.Length > 70 || cols.Length > 70) return null;

        RuledTableGrid? found = null;
        foreach (var rowFamily in Families(rows, MaxRows + 1))
        foreach (var colFamily in Families(cols, MaxColumns + 1))
        {
            var top = rowFamily[0];
            var bottom = rowFamily[^1];
            var left = colFamily[0];
            var right = colFamily[^1];
            int tolX = Tolerance(right.Center - left.Center), tolY = Tolerance(bottom.Center - top.Center);
            if ((rowFamily.Length - 1) * (colFamily.Length - 1) > MaxCells ||
                rowFamily.Any(l => Math.Abs(l.Start - left.Center) > tolX || Math.Abs(l.End - right.Center) > tolX) ||
                colFamily.Any(l => Math.Abs(l.Start - top.Center) > tolY || Math.Abs(l.End - bottom.Center) > tolY))
                continue;
            var candidate = new RuledTableGrid(rowFamily, colFamily, threshold);
            if (!candidate.AllCellsFit() || !ProvenContinuity(luma, width, candidate) ||
                HasExtraDivider(luma, width, candidate, horizontal: true) ||
                HasExtraDivider(luma, width, candidate, horizontal: false))
                continue;
            // If multiple different geometric readings fit, do not pick one silently.
            if (found != null) return null;
            found = candidate;
        }
        return found;
    }

    internal bool HasVisibleInk(ReadOnlySpan<byte> luma, int width, TableCellBounds bounds)
    {
        int target = Math.Max(4, bounds.Width * bounds.Height / 1500), dark = 0;
        // Use a modestly higher threshold than the border detector to refuse a cropped cell
        // with visible text that OCR cannot read, rather than treating it as genuinely blank.
        int inkThreshold = Math.Min(178, DarkThreshold + 16);
        for (int y = bounds.Y; y < bounds.Y + bounds.Height; y++)
            for (int x = bounds.X; x < bounds.X + bounds.Width; x++)
                if (luma[y * width + x] <= inkThreshold && ++dark >= target) return true;
        return false;
    }

    private bool AllCellsFit()
    {
        for (int r = 0; r < RowCount; r++)
            for (int c = 0; c < ColumnCount; c++)
            {
                var size = Cell(r, c);
                if (size.Width < 20 || size.Height < 15) return false;
            }
        return true;
    }

    private static bool ProvenContinuity(ReadOnlySpan<byte> luma, int width, RuledTableGrid grid)
    {
        var horiz = grid._horizontal;
        var vert = grid._vertical;
        for (int i = 0; i + 1 < vert.Length; i++)
            foreach (var row in horiz)
                if (!StrongSegment(luma, width, horizontal: true, row.Center, vert[i].Center, vert[i + 1].Center, grid.DarkThreshold, radius: 1))
                    return false;
        for (int i = 0; i + 1 < horiz.Length; i++)
            foreach (var col in vert)
                if (!StrongSegment(luma, width, horizontal: false, col.Center, horiz[i].Center, horiz[i + 1].Center, grid.DarkThreshold, radius: 1))
                    return false;
        return true;
    }

    private static bool HasExtraDivider(ReadOnlySpan<byte> luma, int width, RuledTableGrid grid, bool horizontal)
    {
        var axis = horizontal ? grid._horizontal : grid._vertical;
        var cross = horizontal ? grid._vertical : grid._horizontal;
        for (int segment = 0; segment < axis.Length - 1; segment++)
        {
            for (int fixedPos = axis[segment].After + 5; fixedPos <= axis[segment + 1].Before - 5; fixedPos++)
            {
                // If a line within a cell almost spans it from border to border, it may be a
                // partially merged table divider or another overlapping grid. Reject the shape.
                for (int i = 0; i + 1 < cross.Length; i++)
                    if (StrongSegment(luma, width, horizontal, fixedPos,
                        cross[i].After + 2, cross[i + 1].Before - 2, grid.DarkThreshold, radius: 0))
                        return true;
            }
        }
        return false;
    }

    private static bool StrongSegment(ReadOnlySpan<byte> pixels, int width, bool horizontal,
        int fixedPos, int start, int end, byte threshold, int radius)
    {
        // No interior run of missing ink wider than 2 pixels, and at least 93% actual evidence.
        int run = 0, dark = 0, length = end - start + 1;
        if (length < 9) return false;
        for (int moving = start; moving <= end; moving++)
        {
            bool ink = false;
            for (int offset = -radius; offset <= radius; offset++)
            {
                int x = horizontal ? moving : fixedPos + offset, y = horizontal ? fixedPos + offset : moving;
                if (x >= 0 && x < width && y >= 0 && (long)y * width + x < pixels.Length &&
                    pixels[y * width + x] <= threshold)
                    ink = true;
            }
            if (ink) { dark++; run = 0; }
            else if (++run > 2) return false;
        }
        return dark * 100 >= length * 93;
    }

    private static IEnumerable<Line[]> Families(Line[] lines, int maxLines)
    {
        var unique = new HashSet<string>(StringComparer.Ordinal);
        foreach (var seed in lines)
        {
            int tolerance = Tolerance(seed.End - seed.Start);
            var matching = lines.Where(l => Math.Abs(l.Start - seed.Start) <= tolerance &&
                Math.Abs(l.End - seed.End) <= tolerance).OrderBy(l => l.Center).ToArray();
            if (matching.Length < 3 || matching.Length > maxLines) continue;
            string shape = string.Join(",", matching.Select(l => l.Center));
            if (unique.Add(shape)) yield return matching;
        }
    }

    private static Line[] Scan(ReadOnlySpan<byte> luma, int width, int height, bool horizontal, byte threshold)
    {
        int along = horizontal ? width : height, across = horizontal ? height : width;
        int minLength = Math.Max(horizontal ? 66 : 45, along / 4);
        int maxThickness = Math.Clamp(across / 80, 7, 22);
        var found = new List<Line>();
        int groupFirst = -1, groupLast = -1, firstStart = 0, firstEnd = 0, startSum = 0, endSum = 0;
        void FinishGroup()
        {
            if (groupFirst < 0) return;
            int count = groupLast - groupFirst + 1;
            if (count <= maxThickness)
                found.Add(new Line((groupFirst + groupLast) / 2, groupFirst, groupLast, startSum / count, endSum / count));
            groupFirst = -1;
        }

        for (int at = 0; at < across; at++)
        {
            int runStart = -1, lastInk = -4, bestStart = -1, bestEnd = -1;
            for (int u = 0; u < along; u++)
            {
                if (luma[horizontal ? at * width + u : u * width + at] > threshold) continue;
                if (runStart < 0 || u - lastInk > 3) runStart = u;
                lastInk = u;
                if (u - runStart > bestEnd - bestStart) { bestStart = runStart; bestEnd = u; }
            }
            if (bestEnd - bestStart + 1 < minLength) { FinishGroup(); continue; }
            int tol = Tolerance(bestEnd - bestStart);
            if (groupFirst < 0 || Math.Abs(bestStart - firstStart) > tol || Math.Abs(bestEnd - firstEnd) > tol)
            {
                FinishGroup();
                groupFirst = at;
                firstStart = bestStart;
                firstEnd = bestEnd;
                startSum = endSum = 0;
            }
            groupLast = at;
            startSum += bestStart;
            endSum += bestEnd;
        }
        FinishGroup();
        return found.ToArray();
    }

    private static int Tolerance(int distance) => Math.Clamp(distance / 60, 4, 13);

    private static int WhitePoint(ReadOnlySpan<byte> pixels)
    {
        Span<int> count = stackalloc int[256];
        count.Clear();
        foreach (byte b in pixels) count[b]++;
        int left = (pixels.Length * 85 + 99) / 100;
        for (int i = 0; i <= 255; i++)
            if ((left -= count[i]) <= 0) return i;
        return 255;
    }
}
