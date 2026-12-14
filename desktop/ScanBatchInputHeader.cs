using System.Buffers.Binary;

namespace CamLabDesktop;

internal enum ScanInputFormat { Jpeg, Png, Bmp, WebP }
internal readonly record struct ScanBatchInputHeader(ScanInputFormat Format, int Width, int Height)
{
    internal static ScanBatchInputHeader Read(Stream input)
    {
        if (!input.CanSeek || input.Length < 8 || input.Length > OriginalImageHeader.MaxFileBytes)
            throw new InvalidDataException("৩২ MiB বা তার কম আকারের ছবি বেছে নিন।");
        input.Position = 0;
        Span<byte> signature = stackalloc byte[12];
        int n = (int)Math.Min(input.Length, signature.Length);
        input.ReadExactly(signature[..n]);
        input.Position = 0;
        if (signature[..2].SequenceEqual("BM"u8)) return ReadBmp(input);
        if (n == 12 && signature[..4].SequenceEqual("RIFF"u8) && signature[8..].SequenceEqual("WEBP"u8)) return ReadWebP(input);
        var jpegPng = OriginalImageHeader.Read(input);
        return new(jpegPng.Format == OriginalImageFormat.Png ? ScanInputFormat.Png : ScanInputFormat.Jpeg,
            jpegPng.Width, jpegPng.Height);
    }

    private static ScanBatchInputHeader ReadBmp(Stream input)
    {
        Span<byte> prefix = stackalloc byte[26];
        input.ReadExactly(prefix);
        uint bytes = BinaryPrimitives.ReadUInt32LittleEndian(prefix[2..]);
        uint pixelOffset = BinaryPrimitives.ReadUInt32LittleEndian(prefix[10..]);
        uint dibSize = BinaryPrimitives.ReadUInt32LittleEndian(prefix[14..]);
        if (bytes != input.Length || pixelOffset < 14 + (long)dibSize || pixelOffset >= bytes)
            throw new InvalidDataException("BMP header or pixel data offset is invalid.");
        if (dibSize == 12)
        {
            if (BinaryPrimitives.ReadUInt16LittleEndian(prefix[22..]) != 1 ||
                BinaryPrimitives.ReadUInt16LittleEndian(prefix[24..]) is not (1 or 4 or 8 or 24))
                throw new InvalidDataException("Unsupported BMP core pixel format.");
            return Bounded(ScanInputFormat.Bmp, BinaryPrimitives.ReadUInt16LittleEndian(prefix[18..]), BinaryPrimitives.ReadUInt16LittleEndian(prefix[20..]));
        }
        if (dibSize is not (40 or 52 or 56 or 64 or 108 or 124))
            throw new InvalidDataException("Unsupported BMP header format.");
        Span<byte> fields = stackalloc byte[8];
        input.ReadExactly(fields);
        int w = BinaryPrimitives.ReadInt32LittleEndian(prefix[18..]);
        int signedHeight = BinaryPrimitives.ReadInt32LittleEndian(prefix[22..]);
        ushort planes = BinaryPrimitives.ReadUInt16LittleEndian(fields);
        ushort depth = BinaryPrimitives.ReadUInt16LittleEndian(fields[2..]);
        uint compression = BinaryPrimitives.ReadUInt32LittleEndian(fields[4..]);
        if (signedHeight == int.MinValue || planes != 1 || depth is not (1 or 4 or 8 or 16 or 24 or 32) ||
            compression > 3 || (compression == 1 && depth != 8) || (compression == 2 && depth != 4) ||
            (compression == 3 && depth is not (16 or 32)) || (signedHeight < 0 && compression is 1 or 2))
            throw new InvalidDataException("Unsupported BMP compression or pixel format.");
        int h = Math.Abs(signedHeight);
        var header = Bounded(ScanInputFormat.Bmp, w, h);
        if (compression is 0 or 3)
        {
            long bitmapBytes = ((long)w * depth + 31) / 32 * 4 * h;
            if (bitmapBytes > bytes - pixelOffset) throw new InvalidDataException("BMP raster is truncated.");
        }
        return header;
    }

    private static ScanBatchInputHeader ReadWebP(Stream input)
    {
        Span<byte> riff = stackalloc byte[12];
        input.ReadExactly(riff);
        if (BinaryPrimitives.ReadUInt32LittleEndian(riff[4..]) + 8L != input.Length)
            throw new InvalidDataException("WebP RIFF length does not match the file.");
        Span<byte> chunk = stackalloc byte[8];
        Span<byte> data = stackalloc byte[10];
        ScanBatchInputHeader? canvas = null, frame = null;
        int count = 0;
        while (input.Position < input.Length)
        {
            if (++count > 1024) throw new InvalidDataException("Too many WebP chunks.");
            input.ReadExactly(chunk);
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
            long next = input.Position + length + (length & 1);
            if (next > input.Length) throw new InvalidDataException("WebP chunk is truncated.");
            var kind = chunk[..4];
            if (kind.SequenceEqual("ANIM"u8) || kind.SequenceEqual("ANMF"u8))
                throw new InvalidDataException("Only still WebP images are supported.");
            if (kind.SequenceEqual("VP8X"u8))
            {
                if (canvas != null || count != 1 || length != 10) throw new InvalidDataException("Invalid extended WebP header.");
                input.ReadExactly(data);
                if ((data[0] & 2) != 0) throw new InvalidDataException("Only still WebP images are supported.");
                canvas = Bounded(ScanInputFormat.WebP, 1 + (data[4] | data[5] << 8 | data[6] << 16), 1 + (data[7] | data[8] << 8 | data[9] << 16));
            }
            if (kind.SequenceEqual("VP8 "u8) || kind.SequenceEqual("VP8L"u8))
            {
                if (frame != null) throw new InvalidDataException("Multiple WebP frames are not supported.");
                if (kind.SequenceEqual("VP8L"u8))
                {
                    if (length < 5) throw new InvalidDataException("Truncated lossless WebP header.");
                    input.ReadExactly(data[..5]);
                    uint packed = BinaryPrimitives.ReadUInt32LittleEndian(data[1..]);
                    if (data[0] != 0x2f || packed >> 29 != 0) throw new InvalidDataException("Invalid lossless WebP header.");
                    frame = Bounded(ScanInputFormat.WebP, 1 + (int)(packed & 0x3fff), 1 + (int)((packed >> 14) & 0x3fff));
                }
                else
                {
                    if (length < 10) throw new InvalidDataException("Truncated lossy WebP header.");
                    input.ReadExactly(data);
                    if ((data[0] & 1) != 0 || !data[3..6].SequenceEqual(new byte[] { 0x9d, 1, 0x2a }))
                        throw new InvalidDataException("Invalid lossy WebP key-frame header.");
                    frame = Bounded(ScanInputFormat.WebP, BinaryPrimitives.ReadUInt16LittleEndian(data[6..]) & 0x3fff,
                        BinaryPrimitives.ReadUInt16LittleEndian(data[8..]) & 0x3fff);
                }
            }
            input.Position = next;
        }
        if (frame is not { } result || (canvas is { } bounds && result != bounds))
            throw new InvalidDataException("WebP canvas and frame dimensions do not match.");
        return result;
    }

    private static ScanBatchInputHeader Bounded(ScanInputFormat kind, int width, int height)
    {
        if (width is < 1 or > OriginalImageHeader.MaxSide || height is < 1 or > OriginalImageHeader.MaxSide ||
            (long)width * height > OriginalImageHeader.MaxPixels)
            throw new InvalidDataException("ছবির মাপ ২৪ মেগাপিক্সেলের সীমার বাইরে।");
        return new(kind, width, height);
    }
}
