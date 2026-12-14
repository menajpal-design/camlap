using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace CamLabDesktop;

internal static class PassportPrintPdf
{
    internal const decimal PresetWidth = 1.48m * 25.4m, PresetHeight = 1.98m * 25.4m;
    internal const decimal PageWidth = 297m, PageHeight = 210m;
    internal sealed record Settings(decimal Width = PresetWidth, decimal Height = PresetHeight,
        decimal HorizontalMargin = 10m, decimal VerticalMargin = 10m, int Rows = 3, bool CutMarks = true);
    internal readonly record struct Tile(decimal X, decimal Y);
    internal readonly record struct Line(decimal X1, decimal Y1, decimal X2, decimal Y2);
    internal sealed record Sheet(Settings Options, Tile[] Tiles, Line[] Marks);

    internal static Sheet Calculate(Settings s)
    {
        const decimal mark = 2m, offset = .75m, edge = .15m;
        decimal clearance = s.CutMarks ? mark + offset + edge : 0;
        if (s.Width < 12 || s.Height < s.Width || s.Height > 250 || s.Rows is < 1 or > 8 ||
            s.HorizontalMargin < clearance || s.HorizontalMargin > 148 || s.VerticalMargin < clearance || s.VerticalMargin > 104)
            throw new ArgumentException("Use upright photo dimensions, 1–8 rows, and at least 2.9 mm margins when cut marks are enabled.");
        decimal gap = (PageWidth - 2 * s.HorizontalMargin - 4 * s.Width) / 3;
        decimal spareY = PageHeight - 2 * s.VerticalMargin - s.Rows * s.Height;
        decimal yGap = s.Rows > 1 ? spareY / (s.Rows - 1) : 0;
        if (gap < 2 * clearance || spareY < 0 || (s.Rows > 1 && yGap < 2 * clearance))
            throw new ArgumentException("Four photos per row, these margins, and cut marks do not fit. Reduce the margins, rows, or photo size. Nothing is resized.");
        var tiles = new List<Tile>();
        var lines = new List<Line>();
        for (int row = 0; row < s.Rows; row++)
        for (int col = 0; col < 4; col++)
        {
            decimal x = s.HorizontalMargin + col * (s.Width + gap);
            decimal y = s.Rows == 1 ? (PageHeight - s.Height) / 2 : s.VerticalMargin + row * (s.Height + yGap);
            tiles.Add(new(x, y));
            if (!s.CutMarks) continue;
            foreach (int xd in new[] { -1, 1 })
            foreach (int yd in new[] { -1, 1 })
            {
                decimal cx = xd < 0 ? x : x + s.Width, cy = yd < 0 ? y : y + s.Height;
                lines.Add(new(cx + xd * offset, cy, cx + xd * (offset + mark), cy));
                lines.Add(new(cx, cy + yd * offset, cx, cy + yd * (offset + mark)));
            }
        }
        return new(s, tiles.ToArray(), lines.ToArray());
    }

    private static string Pt(decimal mm) => (mm * 72m / 25.4m).ToString("0.########", CultureInfo.InvariantCulture);

    internal static void Write(Stream output, Sheet sheet, int width, int height, byte[] rgb)
    {
        if (width <= 0 || height <= 0 || (long)width * height > 10_000_000 || (long)width * height * 3 != rgb.Length)
            throw new ArgumentException("Invalid photo raster.");
        var s = sheet.Options;
        var commands = new StringBuilder("0 G 0.4 w\n");
        foreach (Tile tile in sheet.Tiles)
            commands.Append($"q {Pt(s.Width)} 0 0 {Pt(s.Height)} {Pt(tile.X)} {Pt(PageHeight - tile.Y - s.Height)} cm /Photo Do Q\n");
        foreach (Line mark in sheet.Marks)
            commands.Append($"{Pt(mark.X1)} {Pt(PageHeight - mark.Y1)} m {Pt(mark.X2)} {Pt(PageHeight - mark.Y2)} l S\n");
        using var encoded = new MemoryStream();
        using (var z = new ZLibStream(encoded, CompressionLevel.Optimal, leaveOpen: true)) z.Write(rgb);
        using var pdf = new MemoryStream();
        void Ascii(string value) => pdf.Write(Encoding.ASCII.GetBytes(value));
        var offsets = new List<long>();
        void Obj(string value) { offsets.Add(pdf.Position); Ascii($"{offsets.Count} 0 obj\n{value}"); }
        Ascii("%PDF-1.6\n");
        Obj("<< /Type /Catalog /Pages 2 0 R /ViewerPreferences << /PrintScaling /None >> >>\nendobj\n");
        Obj("<< /Type /Pages /Count 1 /Kids [3 0 R] >>\nendobj\n");
        Obj($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {Pt(PageWidth)} {Pt(PageHeight)}] /Resources << /XObject << /Photo 5 0 R >> >> /Contents 4 0 R >>\nendobj\n");
        string content = commands.ToString();
        Obj($"<< /Length {content.Length} >>\nstream\n{content}endstream\nendobj\n");
        Obj($"<< /Type /XObject /Subtype /Image /Width {width} /Height {height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length {encoded.Length} >>\nstream\n");
        encoded.WriteTo(pdf);
        Ascii("\nendstream\nendobj\n");
        long xref = pdf.Position;
        Ascii("xref\n0 6\n0000000000 65535 f \n");
        foreach (long position in offsets) Ascii(position.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        Ascii($"trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        pdf.WriteTo(output);
    }
}
