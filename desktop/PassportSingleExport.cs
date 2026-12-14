using System.Drawing.Imaging;
using System.Drawing.Drawing2D;

namespace CamLabDesktop;

internal static class PassportSingleExport
{
    private static readonly long[] Qualities = { 96, 92, 86, 78, 68, 56, 44, 32, 22 };
    internal sealed record Prepared(byte[] Bytes, int Width, int Height, int Dpi, bool Jpeg, long? Quality, bool Upsampled);

    internal static Prepared Encode(Bitmap rendered, int dpi, bool jpeg, int? maxKiB, bool upsampled)
    {
        if (dpi is < 72 or > 600 || maxKiB is < 1 or > 32768 ||
            (long)rendered.Width * rendered.Height > PassportSingleDensity.MaxPixels)
            throw new ArgumentException("DPI, মাপ অথবা KiB সীমা সঠিক নয়।");
        int cap = maxKiB.HasValue ? checked(maxKiB.Value * 1024) : PassportSingleDensity.MaxBytes;
        rendered.SetResolution(dpi, dpi);
        using var encoded = new MemoryStream();
        if (!jpeg)
        {
            rendered.Save(encoded, ImageFormat.Png);
            if (encoded.Length > PassportSingleDensity.MaxBytes) throw new InvalidDataException("PNG সীমা ছাড়িয়েছে।");
            byte[] bytes = PassportSingleDensity.TagPng(encoded.ToArray(), dpi);
            if (bytes.Length > cap) throw Impossible(cap);
            return new(bytes, rendered.Width, rendered.Height, dpi, false, null, upsampled);
        }

        using var opaque = new Bitmap(rendered.Width, rendered.Height, PixelFormat.Format24bppRgb);
        opaque.SetResolution(dpi, dpi);
        using (var g = Graphics.FromImage(opaque))
        { g.Clear(Color.White); g.InterpolationMode = InterpolationMode.NearestNeighbor;
          g.DrawImage(rendered, new Rectangle(0, 0, rendered.Width, rendered.Height), 0, 0, rendered.Width, rendered.Height, GraphicsUnit.Pixel); }
        var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        foreach (long quality in Qualities)
        {
            encoded.SetLength(0);
            using var parameters = new EncoderParameters(1);
            parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
            opaque.Save(encoded, codec, parameters);
            if (encoded.Length > cap || encoded.Length > PassportSingleDensity.MaxBytes) continue;
            byte[] bytes = PassportSingleDensity.TagJpeg(encoded.ToArray(), dpi);
            if (bytes.Length <= cap) return new(bytes, rendered.Width, rendered.Height, dpi, true, quality, upsampled);
            if (!maxKiB.HasValue) break;
        }
        throw Impossible(cap);
    }

    private static InvalidOperationException Impossible(int cap) => new(
        $"ছবির পিক্সেল না কমিয়ে নির্বাচিত ফরম্যাটে {cap:N0} বাইটের সীমা মেলেনি। বেশি সীমা বা অন্য ফরম্যাট বেছে নিন। কোনো ফাইল সেভ হয়নি।");

    internal static void SaveNew(Prepared result, string target, string sourcePath)
    {
        string destination = Path.GetFullPath(target);
        string extension = Path.GetExtension(destination).ToLowerInvariant();
        if ((result.Jpeg ? extension is not (".jpg" or ".jpeg") : extension != ".png"))
            throw new ArgumentException("নির্বাচিত ফরম্যাটের সাথে ফাইলের এক্সটেনশন মিলতে হবে।");
        if (string.Equals(destination, sourcePath, StringComparison.OrdinalIgnoreCase) || File.Exists(destination))
            throw new IOException("আগের বা মূল ফাইল পরিবর্তন করা হবে না। নতুন নাম দিন।");
        string temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".camlab-portrait-{Guid.NewGuid():N}.tmp");
        bool owns = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { owns = true; stream.Write(result.Bytes); stream.Flush(flushToDisk: true); }
            File.Move(temporary, destination, overwrite: false);
        }
        finally
        {
            if (owns) { try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
    }

    internal static Prepared RenderAndEncode(PassportOriginalSource source, int turns, int pw, int ph,
        PortraitAnalysis analysis, float zoom, float panX, float panY, int suit, Color color, Bitmap? mask,
        int previewTargetWidth, int previewTargetHeight, int width, int height, int dpi, bool jpeg, int? cap)
    {
        using var original = source.Decode(turns);
        float scaleX = original.Width / (float)pw, scaleY = original.Height / (float)ph;
        var geometry = new PortraitAnalysis
        {
            CenterX = analysis.CenterX * scaleX, CrownY = analysis.CrownY * scaleY,
            ChinY = analysis.ChinY * scaleY, FaceWidth = analysis.FaceWidth * scaleX
        };
        float panRenderX = panX * width / previewTargetWidth, panRenderY = panY * height / previewTargetHeight;
        if (mask != null) PassportOriginalSource.ApplyApprovedMask(original, mask);
        bool upsample = NativeEngine.PassportFrameScale(original.Width, geometry, width, height, zoom) > 1.001f;
        using var rendered = NativeEngine.RenderPassportPhoto(original, geometry, width, height, zoom, panRenderX, panRenderY,
            suit, color, mask != null, mask != null ? original : null);
        return Encode(rendered, dpi, jpeg, cap, upsample);
    }
}
