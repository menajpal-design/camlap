namespace CamLabDesktop;

internal static class PdfPreviewGeometry
{
    internal const int MaxEdge = 960;
    internal const int MaxPngBytes = 8 * 1024 * 1024;
    internal const int MaxInputBytes = 16 * 1024 * 1024;

    internal readonly record struct Box(double X, double Y, double Width, double Height);
    internal readonly record struct NativeViewport(double PageWidth, double PageHeight, Box Crop, Box Media);

    internal static bool MatchesViewport(PdfStickyNote.PageGeometry crop, PdfStickyNote.PageGeometry media, NativeViewport native)
    {
        const double dip = 96d / 72d;
        static bool Near(double actual, double expected) => double.IsFinite(actual) && Math.Abs(actual - expected) <= .75;
        // WinRT page-box metadata keeps native PDF box origins (including bottom-origin Y)
        // in DIPs. Only the raster itself and our UI coordinates are top-origin.
        return Near(native.PageWidth, crop.Width * dip) && Near(native.PageHeight, crop.Height * dip) &&
            Near(native.Crop.Width, crop.Width * dip) && Near(native.Crop.Height, crop.Height * dip) &&
            Near(native.Media.Width, media.Width * dip) && Near(native.Media.Height, media.Height * dip) &&
            Near(native.Crop.X - native.Media.X, (crop.X1 - media.X1) * dip) &&
            Near(native.Crop.Y - native.Media.Y, (crop.Y1 - media.Y1) * dip);
    }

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
