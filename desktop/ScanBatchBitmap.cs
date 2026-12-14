using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace CamLabDesktop;

internal sealed class ScanBatchBitmap : IDisposable
{
    internal Bitmap Raw { get; }
    internal Bitmap Filtered { get; }
    internal long RetainedBytes => 4L * ((long)Raw.Width * Raw.Height + (long)Filtered.Width * Filtered.Height);
    private ScanBatchBitmap(Bitmap raw, Bitmap filtered) { Raw = raw; Filtered = filtered; }

    public void Dispose()
    {
        if (!ReferenceEquals(Raw, Filtered)) Filtered.Dispose();
        Raw.Dispose();
    }

    internal static ScanBatchBitmap Process(string path, int filter, bool autoCrop)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var header = ScanBatchInputHeader.Read(input);
        input.Position = 0;
        using var image = Decode(input, header.Format);
        Guid? expected = header.Format switch
        {
            ScanInputFormat.Jpeg => ImageFormat.Jpeg.Guid, ScanInputFormat.Png => ImageFormat.Png.Guid,
            ScanInputFormat.Bmp => ImageFormat.Bmp.Guid, _ => null
        };
        if (image.Width != header.Width || image.Height != header.Height || (expected.HasValue && image.RawFormat.Guid != expected.Value))
            throw new InvalidDataException("ছবির মাপ বা ফরম্যাট মেলেনি।");
        int orientation = OriginalResolutionImageExport.ReadOrientation(image);
        if (orientation != 1) image.RotateFlip(OriginalResolutionImageExport.OrientationTransform(orientation));
        double scale = Math.Min(1d, 1800d / Math.Max(image.Width, image.Height));
        int w = Math.Max(1, (int)Math.Round(image.Width * scale)), h = Math.Max(1, (int)Math.Round(image.Height * scale));
        Bitmap raw = new(w, h, PixelFormat.Format32bppArgb);
        Bitmap? filtered = null;
        try
        {
            using (var graphics = Graphics.FromImage(raw))
            {
                graphics.Clear(Color.White);
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.DrawImage(image, new Rectangle(0, 0, w, h), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel);
            }
            if (autoCrop)
            {
                var cropped = NativeEngine.AutoCropDocument(raw);
                if (!ReferenceEquals(cropped, raw)) { raw.Dispose(); raw = cropped; }
            }
            filtered = NativeEngine.ApplyDocFilterWithAdjust(raw, filter, 0, 0);
            if (ReferenceEquals(raw, filtered)) filtered = new Bitmap(raw);
            return new(raw, filtered);
        }
        catch { filtered?.Dispose(); raw.Dispose(); throw; }
    }

    private static Image Decode(Stream input, ScanInputFormat kind)
    {
        try { return Image.FromStream(input, useEmbeddedColorManagement: false, validateImageData: kind != ScanInputFormat.WebP); }
        catch (Exception ex) when (kind == ScanInputFormat.WebP &&
            ex is ArgumentException or System.Runtime.InteropServices.ExternalException or OutOfMemoryException)
        { throw new InvalidDataException("এই Windows ইমেজ ডিকোডার WebP খুলতে পারেনি। একই ছবি PNG/JPG করে চেষ্টা করুন।", ex); }
    }
}
