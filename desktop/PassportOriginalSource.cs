using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace CamLabDesktop;

internal sealed class PassportOriginalSource
{
    private readonly byte[] _bytes;
    internal string Path { get; }
    private readonly OriginalImageHeader _header;
    private PassportOriginalSource(string path, byte[] bytes, OriginalImageHeader header)
    { Path = path; _bytes = bytes; _header = header; }

    internal static PassportOriginalSource Capture(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var header = OriginalImageHeader.Read(file);
        byte[] bytes = new byte[checked((int)file.Length)];
        file.Position = 0;
        file.ReadExactly(bytes);
        if (file.ReadByte() != -1) throw new InvalidDataException("ছবিটি পড়ার সময় বদলেছে। আবার খুলুন।");
        return new(System.IO.Path.GetFullPath(path), bytes, header);
    }

    internal Bitmap Decode(int quarterTurns, int? previewEdge = null)
    {
        using var stream = new MemoryStream(_bytes, writable: false);
        using var image = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: true);
        if (image.Width != _header.Width || image.Height != _header.Height || image.RawFormat.Guid !=
            (_header.Format == OriginalImageFormat.Png ? ImageFormat.Png.Guid : ImageFormat.Jpeg.Guid))
            throw new InvalidDataException("মূল ছবির ঘোষিত ফরম্যাট বা মাপ মেলেনি।");
        int orientation = OriginalResolutionImageExport.ReadOrientation(image);
        if (orientation != 1) image.RotateFlip(OriginalResolutionImageExport.OrientationTransform(orientation));
        for (int i = 0; i < quarterTurns % 4; i++) image.RotateFlip(RotateFlipType.Rotate90FlipNone);
        double factor = previewEdge.HasValue ? Math.Min(1d, previewEdge.Value / (double)Math.Max(image.Width, image.Height)) : 1;
        int w = Math.Max(1, (int)Math.Round(image.Width * factor)), h = Math.Max(1, (int)Math.Round(image.Height * factor));
        var result = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        try
        {
            using var g = Graphics.FromImage(result);
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = factor == 1 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
            // Explicit source pixel units prevent physical DPI metadata altering the decode fit.
            g.DrawImage(image, new Rectangle(0, 0, w, h), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel);
            return result;
        }
        catch { result.Dispose(); throw; }
    }

    internal static void ApplyApprovedMask(Bitmap original, Bitmap previewMask)
    {
        int pw = previewMask.Width, ph = previewMask.Height, w = original.Width, h = original.Height;
        var maskBits = previewMask.LockBits(new Rectangle(0, 0, pw, ph), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var mask = new int[pw * ph];
        try
        {
            for (int y = 0; y < ph; y++)
                Marshal.Copy(IntPtr.Add(maskBits.Scan0, y * maskBits.Stride), mask, y * pw, pw);
        }
        finally { previewMask.UnlockBits(maskBits); }
        var originalBits = original.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        var row = new int[w];
        try
        {
            for (int y = 0; y < h; y++)
            {
                int py = (int)((long)y * ph / h);
                IntPtr line = IntPtr.Add(originalBits.Scan0, y * originalBits.Stride);
                Marshal.Copy(line, row, 0, w);
                for (int x = 0; x < w; x++)
                {
                    int px = (int)((long)x * pw / w);
                    int i = py * pw + px, key = mask[i];
                    if ((uint)key >> 24 != 0) continue;
                    if (w != pw || h != ph)
                    {
                        // Keep uncertain boundaries and high-frequency details which the smaller mask did not see.
                        if ((px > 0 && (uint)mask[i - 1] >> 24 != 0) ||
                            (px < pw - 1 && (uint)mask[i + 1] >> 24 != 0) ||
                            (py > 0 && (uint)mask[i - pw] >> 24 != 0) ||
                            (py < ph - 1 && (uint)mask[i + pw] >> 24 != 0)) continue;
                        int value = row[x];
                        if (Math.Abs((value & 255) - (key & 255)) > 16 ||
                            Math.Abs(((value >> 8) & 255) - ((key >> 8) & 255)) > 16 ||
                            Math.Abs(((value >> 16) & 255) - ((key >> 16) & 255)) > 16) continue;
                    }
                    row[x] &= 0x00ffffff;
                }
                Marshal.Copy(row, 0, line, w);
            }
        }
        finally { original.UnlockBits(originalBits); }
    }
}
