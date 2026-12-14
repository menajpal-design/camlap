namespace CamLabDesktop;

internal static class IdCardPrintPdf
{
    internal const decimal Width = 85.60m, Height = 53.98m, PageWidth = 210m, PageHeight = 297m;

    internal static PassportPrintPdf.Tile[] Layout(bool sideBySide, decimal margin, decimal gap)
    {
        decimal usedWidth = sideBySide ? 2 * Width + gap : Width;
        decimal usedHeight = sideBySide ? Height : 2 * Height + gap;
        if (margin < 0 || gap < 0 || usedWidth + 2 * margin > PageWidth || usedHeight + 2 * margin > PageHeight)
            throw new ArgumentException("Both ID-1 sides must fit inside A4 without clipping or resizing. Reduce the gap or margin.");
        decimal x = (PageWidth - usedWidth) / 2, y = (PageHeight - usedHeight) / 2;
        return new[] { new PassportPrintPdf.Tile(x, y),
            new PassportPrintPdf.Tile(x + (sideBySide ? Width + gap : 0), y + (sideBySide ? 0 : Height + gap)) };
    }

    internal static void ValidateAspect(int w, int h)
    {
        if (w <= 0 || h <= 0 || Math.Abs(w / (decimal)h / (Width / Height) - 1) > .02m)
            throw new ArgumentException("Crop and rotate both sides to a landscape ID-1 rectangle first (85.60 × 53.98 mm). The PDF will not crop or substantially stretch your image.");
    }

    internal static void Write(Stream stream, bool sideBySide, decimal margin, decimal gap,
        PassportPrintPdf.Raster front, PassportPrintPdf.Raster back)
    {
        ValidateAspect(front.Width, front.Height);
        ValidateAspect(back.Width, back.Height);
        PassportPrintPdf.WriteImages(stream, PageWidth, PageHeight, Width, Height, Layout(sideBySide, margin, gap),
            Array.Empty<PassportPrintPdf.Line>(), front, back);
    }
}
