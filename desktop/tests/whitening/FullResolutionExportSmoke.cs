using System.Buffers.Binary;
using CamLabDesktop;
#if WINDOWS
using System.Drawing;
using System.Drawing.Imaging;
#endif

static partial class WhiteningSmoke
{
    private static void TestOriginalImageHeaders()
    {
        Require(ReadHeader(PngHeader(6000, 4000)) == new OriginalImageHeader(OriginalImageFormat.Png, 6000, 4000),
            "PNG at the 24 MP ceiling should be accepted");
        Require(ReadHeader(JpegHeader(2400, 1700)) == new OriginalImageHeader(OriginalImageFormat.Jpeg, 2400, 1700),
            "Valid JPEG frame above capped preview size should pass header check");
        ExpectBadHeader(PngHeader(6000, 4001), "PNG over pixel limit");
        ExpectBadHeader(PngHeader(12_001, 1), "PNG over side limit");
        ExpectBadHeader(PngHeader(0, 128), "Zero PNG width");
        ExpectBadHeader(PngHeader(uint.MaxValue, uint.MaxValue), "Overflowing PNG size");
        ExpectBadHeader(JpegHeader(13_000, 2), "JPEG over side limit");
        ExpectBadHeader(JpegHeader(6000, 4001), "JPEG over pixel limit");
        byte[] jpeg = JpegHeader(2400, 1700);
        ExpectBadHeader(jpeg[..^7], "Truncated JPEG scan header");
        byte[] duplicate = [.. jpeg[..15], .. jpeg[2..15], .. jpeg[15..]];
        ExpectBadHeader(duplicate, "Duplicate JPEG frame header");
        ExpectBadHeader("GIF89a0G⚡"u8.ToArray(), "Wrong format");

        using var excessive = new OversizeLengthOnlyStream();
        try
        {
            _ = OriginalImageHeader.Read(excessive);
            throw new Exception("Oversized source was accepted");
        }
        catch (InvalidDataException) { }
        Console.WriteLine("PASS: JPG/PNG source headers reject invalid, duplicate, oversized and truncated declarations before a decoder allocates pixels.");
    }

    private static OriginalImageHeader ReadHeader(byte[] bytes)
    {
        using var input = new MemoryStream(bytes);
        return OriginalImageHeader.Read(input);
    }

    private static void ExpectBadHeader(byte[] bytes, string description)
    {
        try { ReadHeader(bytes); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Expected header rejection: " + description);
    }

    private static byte[] PngHeader(uint width, uint height)
    {
        byte[] fixture =
        [
            137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82,
            0, 0, 0, 0, 0, 0, 0, 0, 8, 6, 0, 0, 0, 0, 0, 0, 0
        ];
        BinaryPrimitives.WriteUInt32BigEndian(fixture.AsSpan(16), width);
        BinaryPrimitives.WriteUInt32BigEndian(fixture.AsSpan(20), height);
        return fixture;
    }

    private static byte[] JpegHeader(ushort width, ushort height)
    {
        // SOI + minimal baseline component declaration + scan header. This exercises preflight only.
        byte[] fixture =
        [
            255, 216, 255, 192, 0, 11, 8, 0, 0, 0, 0, 1, 1, 17, 0,
            255, 218, 0, 8, 1, 1, 0, 0, 63, 0, 23, 255, 217
        ];
        BinaryPrimitives.WriteUInt16BigEndian(fixture.AsSpan(7), height);
        BinaryPrimitives.WriteUInt16BigEndian(fixture.AsSpan(9), width);
        return fixture;
    }

    private sealed class OversizeLengthOnlyStream : MemoryStream
    {
        public override long Length => OriginalImageHeader.MaxFileBytes + 1L;
        public override int Read(Span<byte> buffer)
            => throw new InvalidOperationException("An oversized input should never be read");
    }

#if WINDOWS
    private static void TestOriginalResolutionExport()
    {
        string directory = Path.Combine(Path.GetTempPath(), "camlab-whitening-fullsize-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            // Native production export at twice the fixture width/height: 2200 × 1700,
            // i.e. above the existing document editor's 1800 px decode cap.
            string source = Path.Combine(directory, "source.png");
            string edited = Path.Combine(directory, "output.png");
            string jpg = Path.Combine(directory, "output.jpg");
            using (var inputBitmap = new Bitmap(Width * 2, Height * 2, PixelFormat.Format32bppArgb))
            {
                inputBitmap.SetResolution(300, 240);
                int[] regular = MakeFixture(hardShadow: true), sized = new int[inputBitmap.Width * inputBitmap.Height];
                for (int y = 0; y < inputBitmap.Height; y++)
                    for (int x = 0; x < inputBitmap.Width; x++)
                        sized[y * inputBitmap.Width + x] = regular[(y / 2) * Width + x / 2];
                sized[0] = 0; // exported as transparent PNG or white matte JPEG
                WritePixels(inputBitmap, sized);
                inputBitmap.Save(source, ImageFormat.Png);
            }
            byte[] originalBytes = File.ReadAllBytes(source);
            using (var opened = OriginalResolutionImageExport.Open(source))
            {
                Require(opened.Header == new OriginalImageHeader(OriginalImageFormat.Png, 2200, 1700),
                    "Original input was unexpectedly downsampled");
                var saved = opened.SaveNew(edited, FullResolutionFilter.MagicColor, 0, 0);
                Require(saved.Width == 2200 && saved.Height == 1700, "Full-size PNG export changed original dimensions");
                using (var decoded = new Bitmap(edited))
                {
                    Require(decoded.RawFormat.Guid == ImageFormat.Png.Guid &&
                        decoded.Width == 2200 && decoded.Height == 1700 &&
                        decoded.GetPixel(0, 0).A == 0, "PNG output geometry/format/alpha invalid");
                    using var imageSource = new Bitmap(source);
                    Require(Math.Abs(decoded.HorizontalResolution - imageSource.HorizontalResolution) < 1f &&
                        Math.Abs(decoded.VerticalResolution - imageSource.VerticalResolution) < 1f,
                        "Usable PNG DPI was not preserved");
                    int[] raw = ReadPixels(decoded), sampled = new int[Width * Height];
                    for (int y = 0; y < Height; y++)
                        for (int x = 0; x < Width; x++)
                            sampled[y * Width + x] = raw[(y * 2) * decoded.Width + x * 2];
                    CheckPage(sampled, soft: false, hardShadow: true);
                }

                var other = opened.SaveNew(jpg, FullResolutionFilter.SoftWhite, 0, 0);
                using (var decoded = new Bitmap(jpg))
                {
                    Require(other.Width == 2200 && other.Height == 1700 && decoded.Width == 2200 && decoded.Height == 1700 &&
                        decoded.RawFormat.Guid == ImageFormat.Jpeg.Guid && decoded.GetPixel(0, 0).R >= 235,
                        "JPG output lost full geometry or did not matte transparency onto white");
                    var stamp = decoded.GetPixel(136 * 2, 690 * 2);
                    Require(stamp.R - stamp.G >= 80, "Soft White high-resolution JPEG lost stamp color");
                }

                byte[] editedBytes = File.ReadAllBytes(edited);
                ExpectCollision(() => opened.SaveNew(source, FullResolutionFilter.SoftWhite, 0, 0));
                ExpectCollision(() => opened.SaveNew(edited, FullResolutionFilter.SoftWhite, 0, 0));
                Require(File.ReadAllBytes(edited).SequenceEqual(editedBytes), "An accepted output was overwritten");
            }
            Require(File.ReadAllBytes(source).SequenceEqual(originalBytes), "Full-resolution export changed input bytes");

            // Exercise an oriented source on the actual decoder/encoder route, not just a dimension helper.
            string oriented = Path.Combine(directory, "oriented.jpg");
            string normalized = Path.Combine(directory, "normalized.png");
            using (var bitmap = new Bitmap(64, 32))
            {
                bitmap.SetResolution(240, 300);
                using (var g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.White);
                    g.FillRectangle(Brushes.DarkRed, 2, 3, 15, 8);
                }
                using var jpgBytes = new MemoryStream();
                bitmap.Save(jpgBytes, ImageFormat.Jpeg);
                byte[] orientedBytes = InjectExifRightRotation(jpgBytes.ToArray());
                File.WriteAllBytes(oriented, orientedBytes);
            }
            using (var opened = OriginalResolutionImageExport.Open(oriented))
            {
                Require(opened.Header.Width == 64 && opened.Header.Height == 32, "JPEG preflight did not read encoded geometry");
                var result = opened.SaveNew(normalized, FullResolutionFilter.MagicColor, 0, 0);
                Require(result.Width == 32 && result.Height == 64, "EXIF rotation did not preserve native pixel count and swap axes");
                using var reopened = new Bitmap(normalized);
                var mark = reopened.GetPixel(24, 7);
                Require(mark.R - mark.G >= 50 && reopened.GetPixel(7, 24).R >= 242,
                    "EXIF-normalized output did not move the mark to its expected corner");
            }
            Require(!Directory.EnumerateFiles(directory, ".camlab-edited-*").Any(), "Export leaked staged output files");
        }
        finally { Directory.Delete(directory, recursive: true); }
        Console.WriteLine("PASS: actual Windows original-size edited PNG/JPG reopening, dark side and stamp preservation, alpha, EXIF rotation, no overwrite.");
    }

    private static void ExpectCollision(Action attempt)
    {
        try { attempt(); }
        catch (IOException) { return; }
        throw new InvalidOperationException("Expected source/output collision rejection");
    }

    private static byte[] InjectExifRightRotation(byte[] jpeg)
    {
        byte[] app1 =
        [
            0xff, 0xe1, 0, 34, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0,
            (byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0, // little endian TIFF and first IFD
            1, 0, 0x12, 1, 3, 0, 1, 0, 0, 0, 6, 0, 0, 0, 0, 0, 0, 0
        ];
        // Keep the standard APP0/JFIF segment first if present, as required by some older decoders.
        int at = jpeg[2] == 0xff && jpeg[3] == 0xe0
            ? 4 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(4, 2))
            : 2;
        return [.. jpeg[..at], .. app1, .. jpeg[at..]];
    }
#endif
}
