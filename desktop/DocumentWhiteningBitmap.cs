using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace CamLabDesktop;

[SupportedOSPlatform("windows")]
internal static class DocumentWhiteningBitmap
{
    internal static Bitmap Apply(Bitmap source, bool soft, int brightness, int contrast)
    {
        ArgumentNullException.ThrowIfNull(source);
        int width = source.Width, height = source.Height;
        var result = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        try
        {
            if (float.IsFinite(source.HorizontalResolution) && source.HorizontalResolution > 0f &&
                float.IsFinite(source.VerticalResolution) && source.VerticalResolution > 0f)
                result.SetResolution(source.HorizontalResolution, source.VerticalResolution);

            using (var canvas = Graphics.FromImage(result))
            {
                canvas.CompositingMode = CompositingMode.SourceCopy;
                canvas.DrawImage(source, new Rectangle(0, 0, width, height),
                    0, 0, width, height, GraphicsUnit.Pixel);
            }

            var sampleSize = DocumentWhitening.GetSampleSize(width, height);
            DocumentWhitening model;
            if (sampleSize.Width == width && sampleSize.Height == height)
                model = Estimate(result);
            else
            {
                using var sample = new Bitmap(sampleSize.Width, sampleSize.Height, PixelFormat.Format32bppArgb);
                using (var draw = Graphics.FromImage(sample))
                {
                    draw.CompositingMode = CompositingMode.SourceCopy;
                    draw.InterpolationMode = InterpolationMode.Bilinear;
                    draw.PixelOffsetMode = PixelOffsetMode.Half;
                    using var attributes = new ImageAttributes();
                    attributes.SetWrapMode(WrapMode.TileFlipXY); // no outside-image dark edge during downsampling
                    draw.DrawImage(result, new Rectangle(0, 0, sample.Width, sample.Height),
                        0, 0, width, height, GraphicsUnit.Pixel, attributes);
                }
                model = Estimate(sample);
            }

            // Output is already a private copy. Touch only one scan line plus the bounded sample.
            var row = new int[width];
            var data = result.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < height; y++)
                {
                    IntPtr address = IntPtr.Add(data.Scan0, y * data.Stride);
                    Marshal.Copy(address, row, 0, width);
                    model.ApplyRow(row, y, height, soft, brightness, contrast);
                    Marshal.Copy(row, 0, address, width);
                }
            }
            finally { result.UnlockBits(data); }

            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    private static DocumentWhitening Estimate(Bitmap sample)
    {
        int w = sample.Width, h = sample.Height;
        var pixels = new int[w * h];
        var data = sample.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < h; y++)
                Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), pixels, y * w, w);
        }
        finally { sample.UnlockBits(data); }
        return DocumentWhitening.Estimate(pixels, w, h);
    }
}
