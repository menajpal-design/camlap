namespace CamLabDesktop;

internal static class PdfPreviewGeometry
{
    internal const int MaxEdge = 960;
    internal const int MaxPngBytes = 8 * 1024 * 1024;
    internal const int MaxInputBytes = 16 * 1024 * 1024;

    internal static (int Width, int Height) Size(double pointsWide, double pointsHigh)
    {
        if (!double.IsFinite(pointsWide) || !double.IsFinite(pointsHigh) ||
            pointsWide is < 72 or > 3000 || pointsHigh is < 72 or > 3000)
            throw new NotSupportedException("The page is outside preview geometry bounds.");
        double scale = MaxEdge / Math.Max(pointsWide, pointsHigh);
        return ((int)Math.Round(pointsWide * scale), (int)Math.Round(pointsHigh * scale));
    }

    internal static void ValidatePngHeader(ReadOnlySpan<byte> header, int width, int height)
    {
        if (header.Length < 24 || !header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
            !header.Slice(12, 4).SequenceEqual("IHDR"u8) || width is < 1 or > MaxEdge || height is < 1 or > MaxEdge ||
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(header[16..20]) != width ||
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(header[20..24]) != height)
            throw new InvalidDataException("Native PDF preview dimensions do not match the validated crop.");
    }
}
