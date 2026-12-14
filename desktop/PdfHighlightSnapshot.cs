namespace CamLabDesktop;

/// <summary>Read once from the user's file; preflight, raster and edit consume the same private bytes.</summary>
internal sealed class PdfHighlightSnapshot
{
    private readonly byte[] _bytes;
    internal int Length => _bytes.Length;

    private PdfHighlightSnapshot(byte[] bytes) => _bytes = bytes;

    internal static PdfHighlightSnapshot Capture(string path, long maxBytes)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.SequentialScan);
        if (!file.CanSeek || file.Length is < 8 || file.Length > maxBytes || file.Length > int.MaxValue)
            throw new InvalidDataException("The PDF exceeds the permitted file size.");
        byte[] bytes = new byte[(int)file.Length];
        file.ReadExactly(bytes);
        if (file.ReadByte() != -1) throw new InvalidDataException("The file changed while reading; reopen it.");
        return new(bytes);
    }

    internal Stream OpenRead() => new MemoryStream(_bytes, writable: false);
}
