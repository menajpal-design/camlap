using System.Buffers.Binary;

namespace CamLabDesktop;

internal enum OriginalImageFormat { Jpeg, Png }
internal readonly record struct OriginalImageHeader(OriginalImageFormat Format, int Width, int Height)
{
    internal const int MaxFileBytes = 32 * 1024 * 1024;
    internal const int MaxSide = 12_000;
    internal const long MaxPixels = 24_000_000;

    // Inspect declared dimensions before the platform decoder allocates any image pixels.
    internal static OriginalImageHeader Read(Stream source)
    {
        if (!source.CanRead || !source.CanSeek)
            throw new InvalidDataException("ছবিটি সরাসরি পড়া যায়নি।");
        if (source.Length < 8 || source.Length > MaxFileBytes)
            throw new InvalidDataException("৩২ MiB বা তার কম আকারের JPG/PNG ছবি বেছে নিন।");

        try
        {
            Span<byte> signature = stackalloc byte[8];
            source.Position = 0;
            source.ReadExactly(signature);
            if (signature.SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
                return ReadPng(source);
            if (signature[0] == 255 && signature[1] == 216)
                return ReadJpeg(source);
        }
        catch (EndOfStreamException ex)
        {
            throw new InvalidDataException("ছবির শুরু বা মাপ অসম্পূর্ণ।", ex);
        }

        throw new InvalidDataException("এই টুলে শুধু JPG ও PNG ছবি সমর্থিত।");
    }

    private static OriginalImageHeader ReadPng(Stream source)
    {
        Span<byte> header = stackalloc byte[21]; // length, chunk type and complete 13-byte IHDR
        source.ReadExactly(header);
        if (BinaryPrimitives.ReadUInt32BigEndian(header) != 13 || !header[4..8].SequenceEqual("IHDR"u8))
            throw new InvalidDataException("PNG ছবির হেডার সঠিক নয়।");
        uint w = BinaryPrimitives.ReadUInt32BigEndian(header[8..]);
        uint h = BinaryPrimitives.ReadUInt32BigEndian(header[12..]);
        if (w > int.MaxValue || h > int.MaxValue)
            throw new InvalidDataException("PNG ছবির মাপ অনুমোদিত সীমার বাইরে।");
        return RequireDimensions(OriginalImageFormat.Png, (int)w, (int)h);
    }

    private static OriginalImageHeader ReadJpeg(Stream source)
    {
        source.Position = 2; // Skip SOI.
        OriginalImageHeader? frame = null;
        Span<byte> field = stackalloc byte[5];
        for (int markers = 0; markers < 4096; markers++)
        {
            if (source.ReadByte() != 0xff) break;
            int marker;
            do { marker = source.ReadByte(); } while (marker == 0xff);
            if (marker is -1 or 0 or 0xd8 or 0xd9) break;
            if (marker is 0x01 or >= 0xd0 and <= 0xd7) continue;
            source.ReadExactly(field[..2]);
            int length = BinaryPrimitives.ReadUInt16BigEndian(field);
            if (length < 2 || length - 2 > source.Length - source.Position) break;
            if (marker == 0xda)
            {
                if (length < 6) break;
                return frame ?? throw new InvalidDataException("JPEG ছবির মাপ পাওয়া যায়নি।");
            }

            if (marker is >= 0xc0 and <= 0xcf and not (0xc4 or 0xc8 or 0xcc))
            {
                if (frame != null || length < 8)
                    throw new InvalidDataException("JPEG ছবির ফ্রেম সঠিক নয়।");
                source.ReadExactly(field);
                frame = RequireDimensions(OriginalImageFormat.Jpeg,
                    BinaryPrimitives.ReadUInt16BigEndian(field[3..]),
                    BinaryPrimitives.ReadUInt16BigEndian(field[1..]));
                length -= 5;
            }
            source.Position += length - 2;
        }

        throw new InvalidDataException("JPEG ছবির মাপ পড়া যায়নি।");
    }

    private static OriginalImageHeader RequireDimensions(OriginalImageFormat type, int width, int height)
    {
        if (width <= 0 || height <= 0 || width > MaxSide || height > MaxSide || (long)width * height > MaxPixels)
            throw new InvalidDataException("২৪ মেগাপিক্সেল ও প্রতি পাশে ১২,০০০ পিক্সেলের সীমার মধ্যে ছবি বেছে নিন।");
        return new OriginalImageHeader(type, width, height);
    }
}
