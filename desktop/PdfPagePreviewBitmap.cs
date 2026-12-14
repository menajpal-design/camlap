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
    internal sealed class Diagnostic
    {
        public string Stage { get; internal set; } = "policy";
        public string? ExceptionType { get; internal set; }
        public int? HResult { get; internal set; }
        public PdfPreviewGeometry.NativeViewport? NativeViewport { get; internal set; }
        public int? PngWidth { get; internal set; }
        public int? PngHeight { get; internal set; }
        public ulong? PngBytes { get; internal set; }
    }

    internal readonly record struct Geometry(PdfStickyNote.PageGeometry Visible, PdfStickyNote.PageGeometry Media);

    internal static async Task<Result> TryRenderAsync(PdfHighlightSnapshot snapshot, int pageNumber, Geometry expected, Diagnostic? diagnostic = null)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
        {
            if (diagnostic != null) diagnostic.Stage = "unsupported-os";
            return new(null, "এই Windows সংস্করণে PDF প্রিভিউ নেই।");
        }
        if (snapshot.Length > PdfPreviewGeometry.MaxInputBytes)
        {
            if (diagnostic != null) diagnostic.Stage = "input-limit";
            return new(null, "১৬ MiB-এর বেশি PDF প্রিভিউ করা হবে না।");
        }
        if (Interlocked.CompareExchange(ref _rendering, 1, 0) != 0)
        {
            if (diagnostic != null) diagnostic.Stage = "already-rendering";
            return new(null, "আগের PDF প্রিভিউ চলছে। পরে আবার চেষ্টা করুন।");
        }
        try
        {
            var image = await Task.Run(async () =>
            {
                if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)) throw new PlatformNotSupportedException();
                if (diagnostic != null) diagnostic.Stage = "winrt-method";
                return await RenderWindowsAsync(snapshot, pageNumber, expected, diagnostic).ConfigureAwait(false);
            }).ConfigureAwait(false);
            return new(image, null);
        }
        catch (Exception ex) when (ex is COMException or TypeLoadException or DllNotFoundException or
            TypeInitializationException or NotSupportedException or InvalidOperationException or IOException or InvalidDataException or
            UnauthorizedAccessException or ArgumentException or BadImageFormatException or ExternalException)
        {
            if (diagnostic != null)
            {
                diagnostic.ExceptionType = ex.GetType().Name;
                diagnostic.HResult = ex.HResult;
            }
            // Rendering is optional. Do not leak OS/provider-specific messages or disable the schematic.
            return new(null, "এই পৃষ্ঠার Windows PDF প্রিভিউ পাওয়া যায়নি।");
        }
        finally { Volatile.Write(ref _rendering, 0); }
    }

    [SupportedOSPlatform("windows10.0.17763")]
    private static async Task<Bitmap> RenderWindowsAsync(PdfHighlightSnapshot snapshot, int pageNumber, Geometry expected, Diagnostic? diagnostic)
    {
        if (diagnostic != null) diagnostic.Stage = "page-bounds";
        var size = PdfPreviewGeometry.Size(expected.Visible.Width, expected.Visible.Height);
        if (diagnostic != null) diagnostic.Stage = "project-stream";
        using var local = snapshot.OpenRead();
        using var projected = local.AsRandomAccessStream();
        if (diagnostic != null) diagnostic.Stage = "load-native-document";
        var pdf = await PdfDocument.LoadFromStreamAsync(projected);
        if (pdf.IsPasswordProtected || pdf.PageCount is < 1 or > PdfStickyNote.MaxPages || pageNumber < 1 || pageNumber > pdf.PageCount)
            throw new InvalidDataException("Unsupported native PDF page.");
        if (diagnostic != null) diagnostic.Stage = "load-native-page";
        using var page = pdf.GetPage((uint)(pageNumber - 1));
        if (page.Rotation != PdfPageRotation.Normal)
            throw new NotSupportedException("Native preview does not support page rotation.");
        if (diagnostic != null) diagnostic.Stage = "verify-viewport";
        var osCrop = page.Dimensions.CropBox;
        var osMedia = page.Dimensions.MediaBox;
        var measured = new PdfPreviewGeometry.NativeViewport(page.Size.Width, page.Size.Height,
            new(osCrop.X, osCrop.Y, osCrop.Width, osCrop.Height),
            new(osMedia.X, osMedia.Y, osMedia.Width, osMedia.Height));
        if (diagnostic != null) diagnostic.NativeViewport = measured;
        if (!PdfPreviewGeometry.MatchesViewport(expected.Visible, expected.Media, measured))
            throw new NotSupportedException("PDF render viewport does not match the editing crop.");
        if (diagnostic != null) diagnostic.Stage = "render-png";
        using var output = new InMemoryRandomAccessStream();
        var options = new PdfPageRenderOptions
        {
            DestinationWidth = (uint)size.Width, DestinationHeight = (uint)size.Height,
            BitmapEncoderId = BitmapEncoder.PngEncoderId
        };
        await page.RenderToStreamAsync(output, options);
        if (diagnostic != null)
        {
            diagnostic.Stage = "verify-png";
            diagnostic.PngBytes = output.Size;
        }
        if (output.Size < 24 || output.Size > PdfPreviewGeometry.MaxPngBytes)
            throw new InvalidDataException("Native preview output exceeds bounds.");
        output.Seek(0);
        using var rendered = output.AsStreamForRead();
        byte[] header = new byte[24];
        await rendered.ReadExactlyAsync(header);
        if (diagnostic != null)
        {
            diagnostic.PngWidth = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(16, 4));
            diagnostic.PngHeight = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(20, 4));
        }
        PdfPreviewGeometry.ValidatePngHeader(header, size.Width, size.Height);
        if (diagnostic != null) diagnostic.Stage = "decode-png";
        rendered.Position = 0;
        using var decoded = Image.FromStream(rendered, useEmbeddedColorManagement: false, validateImageData: true);
        if (decoded.Width != size.Width || decoded.Height != size.Height)
            throw new InvalidDataException("Native raster and PNG header do not agree.");
        var bitmap = new Bitmap(decoded);
        if (diagnostic != null) diagnostic.Stage = "rendered";
        return bitmap;
    }
}
