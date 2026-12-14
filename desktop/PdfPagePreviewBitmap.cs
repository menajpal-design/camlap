using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace CamLabDesktop;

internal static class PdfPagePreviewBitmap
{
    private static int _rendering;
    internal sealed record Result(Bitmap? Image, string? Error);
    internal readonly record struct Geometry(PdfStickyNote.PageGeometry Visible, PdfStickyNote.PageGeometry Media);

    internal static async Task<Result> TryRenderAsync(PdfHighlightSnapshot snapshot, int pageNumber, Geometry expected)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
            return new(null, "এই Windows সংস্করণে PDF প্রিভিউ নেই।");
        if (snapshot.Length > PdfPreviewGeometry.MaxInputBytes)
            return new(null, "১৬ MiB-এর বেশি PDF প্রিভিউ করা হবে না।");
        if (Interlocked.CompareExchange(ref _rendering, 1, 0) != 0)
            return new(null, "আগের PDF প্রিভিউ চলছে। পরে আবার চেষ্টা করুন।");
        try
        {
            var image = await Task.Run(async () =>
            {
                if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)) throw new PlatformNotSupportedException();
                return await RenderWindowsAsync(snapshot, pageNumber, expected).ConfigureAwait(false);
            }).ConfigureAwait(false);
            return new(image, null);
        }
        catch (Exception ex) when (ex is COMException or TypeLoadException or DllNotFoundException or
            TypeInitializationException or NotSupportedException or InvalidOperationException or IOException or InvalidDataException or
            UnauthorizedAccessException or ArgumentException or BadImageFormatException or ExternalException)
        {
            // Rendering is optional. Do not leak OS/provider-specific messages or disable the schematic.
            return new(null, "এই পৃষ্ঠার Windows PDF প্রিভিউ পাওয়া যায়নি।");
        }
        finally { Volatile.Write(ref _rendering, 0); }
    }

    [SupportedOSPlatform("windows10.0.17763")]
    private static async Task<Bitmap> RenderWindowsAsync(PdfHighlightSnapshot snapshot, int pageNumber, Geometry expected)
    {
        var size = PdfPreviewGeometry.Size(expected.Visible.Width, expected.Visible.Height);
        using var local = snapshot.OpenRead();
        using var projected = local.AsRandomAccessStream();
        var pdf = await PdfDocument.LoadFromStreamAsync(projected);
        if (pdf.IsPasswordProtected || pdf.PageCount is < 1 or > PdfStickyNote.MaxPages || pageNumber < 1 || pageNumber > pdf.PageCount)
            throw new InvalidDataException("Unsupported native PDF page.");
        using var page = pdf.GetPage((uint)(pageNumber - 1));
        if (page.Rotation != PdfPageRotation.Normal)
            throw new NotSupportedException("Native preview does not support page rotation.");
        VerifyGeometry(page, expected);
        using var output = new InMemoryRandomAccessStream();
        var options = new PdfPageRenderOptions
        {
            DestinationWidth = (uint)size.Width, DestinationHeight = (uint)size.Height,
            BitmapEncoderId = BitmapEncoder.PngEncoderId
        };
        await page.RenderToStreamAsync(output, options);
        if (output.Size < 24 || output.Size > PdfPreviewGeometry.MaxPngBytes)
            throw new InvalidDataException("Native preview output exceeds bounds.");
        output.Seek(0);
        using var rendered = output.AsStreamForRead();
        byte[] header = new byte[24];
        await rendered.ReadExactlyAsync(header);
        PdfPreviewGeometry.ValidatePngHeader(header, size.Width, size.Height);
        rendered.Position = 0;
        using var decoded = Image.FromStream(rendered, useEmbeddedColorManagement: false, validateImageData: true);
        if (decoded.Width != size.Width || decoded.Height != size.Height)
            throw new InvalidDataException("Native raster and PNG header do not agree.");
        return new Bitmap(decoded);
    }

    [SupportedOSPlatform("windows10.0.17763")]
    private static void VerifyGeometry(PdfPage page, Geometry expected)
    {
        const double dip = 96d / 72d;
        static bool Near(double actual, double target) => double.IsFinite(actual) && Math.Abs(actual - target) <= .75;
        var osCrop = page.Dimensions.CropBox;
        var osMedia = page.Dimensions.MediaBox;
        if (!Near(page.Size.Width, expected.Visible.Width * dip) || !Near(page.Size.Height, expected.Visible.Height * dip) ||
            !Near(osCrop.Width, expected.Visible.Width * dip) || !Near(osCrop.Height, expected.Visible.Height * dip) ||
            !Near(osMedia.Width, expected.Media.Width * dip) || !Near(osMedia.Height, expected.Media.Height * dip) ||
            !Near(osCrop.X - osMedia.X, (expected.Visible.X1 - expected.Media.X1) * dip) ||
            !Near(osCrop.Y - osMedia.Y, (expected.Media.Y2 - expected.Visible.Y2) * dip))
            throw new NotSupportedException("PDF render viewport does not match the editing crop.");
    }
}
