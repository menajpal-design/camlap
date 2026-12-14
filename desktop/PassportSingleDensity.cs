using System.Buffers.Binary;

namespace CamLabDesktop;

internal static class PassportSingleDensity
{
    internal const int MaxPixels = 6_000_000, MaxBytes = 32 * 1024 * 1024;

    internal static (int Width, int Height) Dimensions(decimal mmWidth, decimal mmHeight, int dpi)
    {
        if (dpi is < 72 or > 600 || mmWidth is < 12 or > 250 || mmHeight is < 12 or > 250)
            throw new ArgumentException("ছবির মাপ ও DPI অনুমোদিত সীমার বাইরে।");
        int width = (int)Math.Round(mmWidth * dpi / 25.4m, MidpointRounding.AwayFromZero);
        int height = (int)Math.Round(mmHeight * dpi / 25.4m, MidpointRounding.AwayFromZero);
        if ((long)width * height > MaxPixels)
            throw new ArgumentException("আউটপুট সর্বোচ্চ ৬ মেগাপিক্সেল হতে পারবে। DPI বা মাপ নিজে কমান।");
        return (width, height);
    }

    internal static byte[] TagPng(byte[] input, int dpi)
    {
        if (input.Length is < 45 or > MaxBytes ||
            !input.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
            BinaryPrimitives.ReadUInt32BigEndian(input.AsSpan(8, 4)) != 13 ||
            !input.AsSpan(12, 4).SequenceEqual("IHDR"u8))
            throw new InvalidDataException("Invalid PNG encoder output.");
        Span<byte> density = stackalloc byte[21];
        BinaryPrimitives.WriteUInt32BigEndian(density, 9);
        "pHYs"u8.CopyTo(density[4..]);
        uint ppm = (uint)Math.Round(dpi / .0254);
        BinaryPrimitives.WriteUInt32BigEndian(density[8..], ppm);
        BinaryPrimitives.WriteUInt32BigEndian(density[12..], ppm);
        density[16] = 1;
        uint crc = uint.MaxValue;
        foreach (byte b in density[4..17])
        {
            crc ^= b;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) == 1 ? 0xedb88320u : 0);
        }
        BinaryPrimitives.WriteUInt32BigEndian(density[17..], ~crc);

        using var output = new MemoryStream(input.Length + density.Length);
        output.Write(input.AsSpan(0, 33)); // signature and IHDR
        output.Write(density);
        bool ended = false;
        for (int i = 33; i <= input.Length - 12;)
        {
            uint length = BinaryPrimitives.ReadUInt32BigEndian(input.AsSpan(i, 4));
            if (length > input.Length - i - 12) throw new InvalidDataException("Invalid PNG chunk.");
            int bytes = checked((int)length + 12);
            var type = input.AsSpan(i + 4, 4);
            if (!type.SequenceEqual("pHYs"u8)) output.Write(input.AsSpan(i, bytes));
            i += bytes;
            if (type.SequenceEqual("IEND"u8)) { ended = i == input.Length && length == 0; break; }
        }
        if (!ended || output.Length > MaxBytes) throw new InvalidDataException("Invalid or oversize PNG encoder output.");
        return output.ToArray();
    }

    internal static byte[] TagJpeg(byte[] jpeg, int dpi)
    {
        if (jpeg.Length is < 20 or > MaxBytes || jpeg[0] != 0xff || jpeg[1] != 0xd8)
            throw new InvalidDataException("Invalid JPEG encoder output.");
        for (int i = 2; i + 4 <= jpeg.Length;)
        {
            if (jpeg[i] != 0xff) throw new InvalidDataException("Invalid JPEG marker.");
            int marker = jpeg[i + 1];
            if (marker is 0xda or 0xd9) break;
            int length = BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(i + 2, 2));
            if (length < 2 || length > jpeg.Length - i - 2) throw new InvalidDataException("Invalid JPEG segment.");
            if (marker == 0xe0 && length >= 16 && jpeg.AsSpan(i + 4, 5).SequenceEqual("JFIF\0"u8))
            {
                jpeg[i + 11] = 1;
                BinaryPrimitives.WriteUInt16BigEndian(jpeg.AsSpan(i + 12, 2), (ushort)dpi);
                BinaryPrimitives.WriteUInt16BigEndian(jpeg.AsSpan(i + 14, 2), (ushort)dpi);
                return jpeg;
            }
            i += 2 + length;
        }
        byte[] jfif = { 0xff, 0xe0, 0, 16, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 1, 0, 0, 0, 0, 0, 0 };
        BinaryPrimitives.WriteUInt16BigEndian(jfif.AsSpan(12, 2), (ushort)dpi);
        BinaryPrimitives.WriteUInt16BigEndian(jfif.AsSpan(14, 2), (ushort)dpi);
        if (jpeg.Length + jfif.Length > MaxBytes) throw new InvalidDataException("JPEG encoder output is too large.");
        var result = new byte[jpeg.Length + jfif.Length];
        jpeg.AsSpan(0, 2).CopyTo(result);
        jfif.CopyTo(result, 2);
        jpeg.AsSpan(2).CopyTo(result.AsSpan(2 + jfif.Length));
        return result;
    }
}
