using System.Buffers.Binary;
using System.Drawing;
using System.IO.Compression;

namespace CamLabDesktop;

internal sealed class SignatureInk
{
    internal const int MaxStrokes = 64, MaxStrokePoints = 1024;
    private const int HistoryLimit = 32;
    private readonly List<PointF[][]> _undo = new(), _redo = new();
    internal PointF[][] Strokes { get; private set; } = Array.Empty<PointF[]>();
    internal bool CanUndo => _undo.Count > 0;
    internal bool CanRedo => _redo.Count > 0;

    internal bool Add(IReadOnlyList<PointF> points)
    {
        if (points.Count is < 1 or > MaxStrokePoints || Strokes.Length >= MaxStrokes ||
            points.Any(p => !float.IsFinite(p.X) || !float.IsFinite(p.Y) || p.X < 0 || p.Y < 0 || p.X > 1 || p.Y > 1)) return false;
        var next = Strokes.Append(points.ToArray()).ToArray();
        if (next.Sum(Length) > 48) return false;
        Change(next);
        return true;
    }

    private static double Length(PointF[] points)
    {
        double length = 0;
        for (int i = 1; i < points.Length; i++)
        {
            double x = points[i].X - points[i - 1].X, y = points[i].Y - points[i - 1].Y;
            length += Math.Sqrt(x * x + y * y);
        }
        return length;
    }

    internal void Clear() { if (Strokes.Length > 0) Change(Array.Empty<PointF[]>()); }
    internal void Undo() => Recall(_undo, _redo);
    internal void Redo() => Recall(_redo, _undo);
    private void Change(PointF[][] next) { Push(_undo, Strokes); Strokes = next; _redo.Clear(); }
    private static void Push(List<PointF[][]> history, PointF[][] state)
    { if (history.Count == HistoryLimit) history.RemoveAt(0); history.Add(state); }
    private void Recall(List<PointF[][]> from, List<PointF[][]> to)
    { if (from.Count == 0) return; Push(to, Strokes); Strokes = from[^1]; from.RemoveAt(from.Count - 1); }

    internal void WriteTransparentPng(Stream output)
    {
        if (Strokes.Length == 0) throw new ArgumentException("Draw a signature first.");
        // Match the editor's 315:110 aspect ratio at 4× resolution, including safe edge padding.
        const int width = 1260, height = 440, pad = 8;
        const float radius = 5f;
        var mask = new byte[width * height];
        void Stamp(float x, float y)
        {
            for (int yy = (int)MathF.Floor(y - radius - .5f); yy <= (int)MathF.Ceiling(y + radius + .5f); yy++)
            for (int xx = (int)MathF.Floor(x - radius - .5f); xx <= (int)MathF.Ceiling(x + radius + .5f); xx++)
            {
                float dx = xx - x, dy = yy - y;
                byte alpha = (byte)MathF.Round(255 * Math.Clamp(radius + .5f - MathF.Sqrt(dx * dx + dy * dy), 0f, 1f));
                int i = yy * width + xx;
                mask[i] = Math.Max(mask[i], alpha);
            }
        }
        PointF Map(PointF p) => new(pad + p.X * (width - 1 - 2 * pad), pad + p.Y * (height - 1 - 2 * pad));
        foreach (var stroke in Strokes)
        {
            var last = Map(stroke[0]);
            Stamp(last.X, last.Y);
            foreach (PointF point in stroke.Skip(1))
            {
                var next = Map(point);
                float dx = next.X - last.X, dy = next.Y - last.Y;
                int steps = Math.Max(1, (int)MathF.Ceiling(2 * MathF.Sqrt(dx * dx + dy * dy)));
                for (int i = 1; i <= steps; i++) Stamp(last.X + dx * i / steps, last.Y + dy * i / steps);
                last = next;
            }
        }
        int left = width, top = height, right = -1, bottom = -1;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            if (mask[y * width + x] == 0) continue;
            left = Math.Min(left, x); right = Math.Max(right, x);
            top = Math.Min(top, y); bottom = Math.Max(bottom, y);
        }
        const int trimPadding = 6;
        int outWidth = right - left + 1 + 2 * trimPadding, outHeight = bottom - top + 1 + 2 * trimPadding;
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            byte[] row = new byte[1 + outWidth * 4]; // filter byte + straight RGBA
            for (int y = 0; y < outHeight; y++)
            {
                int sourceY = top + y - trimPadding;
                for (int x = 0; x < outWidth; x++)
                {
                    int i = 1 + x * 4;
                    byte alpha = y < trimPadding || y >= outHeight - trimPadding ||
                        x < trimPadding || x >= outWidth - trimPadding ? (byte)0 :
                        mask[sourceY * width + left + x - trimPadding];
                    row[i] = alpha == 0 ? (byte)0 : (byte)15;
                    row[i + 1] = alpha == 0 ? (byte)0 : (byte)23;
                    row[i + 2] = alpha == 0 ? (byte)0 : (byte)42;
                    row[i + 3] = alpha;
                }
                z.Write(row);
            }
        }
        output.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        Span<byte> header = stackalloc byte[13];
        header.Clear();
        BinaryPrimitives.WriteInt32BigEndian(header, outWidth);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], outHeight);
        header[8] = 8; header[9] = 6;
        Chunk(output, "IHDR"u8, header);
        Chunk(output, "IDAT"u8, compressed.ToArray());
        Chunk(output, "IEND"u8, ReadOnlySpan<byte>.Empty);
    }

    private static void Chunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> bytes)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buffer, bytes.Length);
        output.Write(buffer); output.Write(type); output.Write(bytes);
        uint crc = uint.MaxValue;
        static uint Accumulate(uint crc, ReadOnlySpan<byte> span)
        {
            foreach (byte b in span)
            {
                crc ^= b;
                for (int bit = 0; bit < 8; bit++)
                    crc = (crc >> 1) ^ ((crc & 1) == 1 ? 0xedb88320u : 0);
            }
            return crc;
        }
        crc = Accumulate(Accumulate(crc, type), bytes);
        BinaryPrimitives.WriteUInt32BigEndian(buffer, ~crc);
        output.Write(buffer);
    }
}
