using System.Buffers.Binary;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace CamLabDesktop;

internal enum FullResolutionFilter { MagicColor = 2, SoftWhite = 6 }
internal readonly record struct FullResolutionExportResult(int Width, int Height, string Path);

/// <summary>One separately selected, size-bounded source. The file is read-only and is never a vault edit.</summary>
[SupportedOSPlatform("windows")]
internal sealed class OriginalResolutionImageExport : IDisposable
{
    private readonly FileStream _input;
    private readonly string _sourcePath;
    internal OriginalImageHeader Header { get; }

    private OriginalResolutionImageExport(string sourcePath, FileStream input, OriginalImageHeader header)
    {
        _sourcePath = sourcePath;
        _input = input;
        Header = header;
    }

    internal static OriginalResolutionImageExport Open(string path)
    {
        string fullPath = Path.GetFullPath(path);
        // Retain this exact source across the UI dialog. Windows denies changes/deletion while open.
        var input = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        try { return new OriginalResolutionImageExport(fullPath, input, OriginalImageHeader.Read(input)); }
        catch { input.Dispose(); throw; }
    }

    internal FullResolutionExportResult SaveNew(string destination, FullResolutionFilter filter, int brightness, int contrast)
    {
        if (filter is not (FullResolutionFilter.MagicColor or FullResolutionFilter.SoftWhite))
            throw new ArgumentOutOfRangeException(nameof(filter));
        if (brightness is < -50 or > 50 || contrast is < -50 or > 50)
            throw new ArgumentException("উজ্জ্বলতা ও কনট্রাস্ট −৫০ থেকে ৫০-এর মধ্যে রাখুন।");

        string output = Path.GetFullPath(destination);
        if (StringComparer.OrdinalIgnoreCase.Equals(_sourcePath, output) || File.Exists(output) || Directory.Exists(output))
            throw new IOException("মূল বা আগের ফাইল বদলানো যাবে না। এডিট করা কপির জন্য নতুন নাম দিন।");
        string extension = Path.GetExtension(output).ToLowerInvariant();
        bool jpeg = extension is ".jpg" or ".jpeg";
        if (!jpeg && extension != ".png") throw new ArgumentException("কপিটি JPG বা PNG হিসেবে সেভ করুন।");

        _input.Position = 0;
        string temporary = Path.Combine(Path.GetDirectoryName(output)!, $".camlab-edited-{Guid.NewGuid():N}.tmp");
        bool ownTemporary = false;
        try
        {
            using var decoded = Image.FromStream(_input, useEmbeddedColorManagement: false, validateImageData: true);
            Guid expectedFormat = Header.Format == OriginalImageFormat.Jpeg ? ImageFormat.Jpeg.Guid : ImageFormat.Png.Guid;
            if (decoded is not Bitmap bitmap || decoded.RawFormat.Guid != expectedFormat ||
                decoded.Width != Header.Width || decoded.Height != Header.Height)
                throw new InvalidDataException("ছবিটি ঘোষিত মাপ বা ফরম্যাটে খোলা যায়নি।");

            float dpiX = UsableDpi(bitmap.HorizontalResolution), dpiY = UsableDpi(bitmap.VerticalResolution);
            int orientation = ReadOrientation(bitmap);
            var transform = orientation switch
            {
                2 => RotateFlipType.RotateNoneFlipX,
                3 => RotateFlipType.Rotate180FlipNone,
                4 => RotateFlipType.Rotate180FlipX,
                5 => RotateFlipType.Rotate90FlipX,
                6 => RotateFlipType.Rotate90FlipNone,
                7 => RotateFlipType.Rotate270FlipX,
                8 => RotateFlipType.Rotate270FlipNone,
                _ => RotateFlipType.RotateNoneFlipNone
            };
            // Orientation is applied only to the decoded pixels, not the input file.
            if (orientation != 1) bitmap.RotateFlip(transform);
            bool swapAxes = orientation is >= 5 and <= 8;
            if (bitmap.Width != (swapAxes ? Header.Height : Header.Width) ||
                bitmap.Height != (swapAxes ? Header.Width : Header.Height))
                throw new InvalidDataException("ছবির দিক ঠিক করার পরে মূল পিক্সেল মেলেনি।");
            bitmap.SetResolution(swapAxes ? dpiY : dpiX, swapAxes ? dpiX : dpiY);

            using var edited = NativeEngine.ApplyDocFilterWithAdjust(bitmap, (int)filter, brightness, contrast);
            if (edited.Width != bitmap.Width || edited.Height != bitmap.Height)
                throw new InvalidDataException("ফিল্টারের পরে মূল পিক্সেল মেলেনি।");

            // The filter keeps PNG alpha. JPG has no alpha, so explicitly composite onto white.
            if (jpeg) UseWhiteBackground(edited);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                ownTemporary = true;
                if (jpeg)
                {
                    using var parameters = new EncoderParameters(1);
                    parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 95L);
                    var encoder = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                    edited.Save(stream, encoder, parameters);
                }
                else
                {
                    edited.Save(stream, ImageFormat.Png);
                }
                stream.Flush(flushToDisk: true);
                if (stream.Length == 0) throw new IOException("এডিট করা ছবিটি লেখা যায়নি।");
            }
            // A same-directory move with overwrite disabled also protects against a file created during export.
            File.Move(temporary, output, overwrite: false);
            return new FullResolutionExportResult(edited.Width, edited.Height, output);
        }
        finally
        {
            if (ownTemporary)
            {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private static float UsableDpi(float dpi) => float.IsFinite(dpi) && dpi is >= 1f and <= 9600f ? dpi : 96f;

    private static int ReadOrientation(Image bitmap)
    {
        try
        {
            var item = bitmap.GetPropertyItem(0x0112);
            if (item?.Type != 3 || item.Value is not { Length: >= 2 } bytes) return 1;
            int orientation = BinaryPrimitives.ReadUInt16LittleEndian(bytes);
            if (orientation is < 1 or > 8) orientation = BinaryPrimitives.ReadUInt16BigEndian(bytes);
            return orientation is >= 1 and <= 8 ? orientation : 1;
        }
        catch (ArgumentException) { return 1; } // this raster carries no EXIF orientation
    }

    private static void UseWhiteBackground(Bitmap bitmap)
    {
        int width = bitmap.Width, height = bitmap.Height;
        var scanLine = new int[width];
        var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < height; y++)
            {
                IntPtr address = IntPtr.Add(data.Scan0, y * data.Stride);
                Marshal.Copy(address, scanLine, 0, width);
                bool changed = false;
                for (int x = 0; x < width; x++)
                {
                    int pixel = scanLine[x];
                    int alpha = (int)((uint)pixel >> 24);
                    if (alpha == 255) continue;
                    int add = (255 - alpha) * 255 + 127;
                    int r = (((pixel >> 16) & 255) * alpha + add) / 255;
                    int g = (((pixel >> 8) & 255) * alpha + add) / 255;
                    int b = ((pixel & 255) * alpha + add) / 255;
                    scanLine[x] = unchecked((int)0xff000000) | r << 16 | g << 8 | b;
                    changed = true;
                }
                if (changed) Marshal.Copy(scanLine, 0, address, width);
            }
        }
        finally { bitmap.UnlockBits(data); }
    }

    public void Dispose() => _input.Dispose();
}
