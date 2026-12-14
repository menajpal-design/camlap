using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Annotations;
using PdfSharp.Pdf.IO;

namespace CamLabDesktop;

internal static class PdfStickyNote
{
    internal const long MaxBytes = 32L * 1024 * 1024;
    internal const int MaxPages = 500, MaxText = 1000;

    internal static PdfDocument OpenForCopy(Stream source)
    {
        if (!source.CanSeek || source.Length <= 0 || source.Length > MaxBytes)
            throw new ArgumentException("The source PDF must be 32 MiB or smaller.");
        // PDFsharp 6.2.4 does not consistently report a direct /Encrypt dictionary.
        // Trailer/xref dictionary names are not inside compressed object streams.
        // Scan conservatively and recognize PDF #xx name escapes; a false positive is safer than a rewrite.
        byte[] bytes = new byte[(int)source.Length];
        source.Position = 0;
        source.ReadExactly(bytes);
        source.Position = 0;
        if (ContainsEncryptName(bytes)) throw new NotSupportedException("Encrypted PDFs cannot be annotated.");
        var document = PdfReader.Open(source, PdfDocumentOpenMode.Modify);
        try
        {
            if (document.SecuritySettings.IsEncrypted)
                throw new NotSupportedException("Encrypted PDFs cannot be annotated.");
            if (document.PageCount is < 1 or > MaxPages)
                throw new NotSupportedException("Only PDFs with 1–500 pages are supported.");
            foreach (var value in document.Internals.GetAllObjects())
            {
                if (value is not PdfDictionary d) continue;
                if (d.Elements.ContainsKey("/AcroForm") || d.Elements.ContainsKey("/Perms") ||
                    d.Elements.ContainsKey("/DSS") || d.Elements.ContainsKey("/ByteRange") ||
                    d.Elements.GetName("/Type") is "/Sig" or "/DocTimeStamp" ||
                    d.Elements.GetName("/FT") == "/Sig")
                    throw new NotSupportedException("Signed, certified and interactive form PDFs cannot be annotated.");
            }
            return document;
        }
        catch { document.Dispose(); throw; }
    }

    private static bool ContainsEncryptName(ReadOnlySpan<byte> data)
    {
        static int Hex(byte b) => b is >= (byte)'0' and <= (byte)'9' ? b - '0' :
            b is >= (byte)'a' and <= (byte)'f' ? b - 'a' + 10 :
            b is >= (byte)'A' and <= (byte)'F' ? b - 'A' + 10 : -1;
        static bool Delimiter(byte b) => b is 0 or 9 or 10 or 12 or 13 or 32 or
            (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']' or (byte)'{' or (byte)'}' or (byte)'/' or (byte)'%';
        for (int i = 0; i < data.Length; i++)
        {
            if (data[i] != '/') continue;
            int cursor = i + 1; bool equal = true;
            foreach (byte expected in "Encrypt"u8)
            {
                if (cursor >= data.Length) { equal = false; break; }
                int actual = data[cursor++];
                if (actual == '#' && cursor + 1 < data.Length)
                {
                    int hi = Hex(data[cursor]), lo = Hex(data[cursor + 1]);
                    if (hi >= 0 && lo >= 0) { actual = hi * 16 + lo; cursor += 2; }
                }
                if (actual != expected) { equal = false; break; }
            }
            if (equal && (cursor == data.Length || Delimiter(data[cursor]))) return true;
        }
        return false;
    }

    internal static void SaveNewCopy(PdfDocument document, int pageNumber, string content, bool right, string destination)
    {
        if (pageNumber < 1 || pageNumber > document.PageCount)
            throw new ArgumentOutOfRangeException(nameof(pageNumber));
        content = content.Trim();
        if (content.Length is < 1 or > MaxText || content.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
            throw new ArgumentException("Enter a plain-text note of up to 1,000 characters.");
        var page = document.Pages[pageNumber - 1];
        if (page.Rotate % 360 != 0)
            throw new NotSupportedException("Sticky note placement is not supported on rotated pages.");
        var box = page.CropBox;
        if (box.Width == 0 || box.Height == 0) box = page.MediaBox;
        if (box.Width is < 72 or > 14400 || box.Height is < 72 or > 14400)
            throw new NotSupportedException("Unsupported page geometry.");
        const double inset = 16, size = 20;
        double x = right ? box.X2 - inset - size : box.X1 + inset;
        double y = box.Y2 - inset - size;
        var note = new PdfTextAnnotation(document)
        {
            Contents = content,
            Title = "camlab",
            Icon = PdfTextAnnotationIcon.Note,
            Color = XColors.Gold,
            Rectangle = new PdfRectangle(new XPoint(x, y), new XPoint(x + size, y + size))
        };
        // Never open an existing destination for writing, including aliases of the source.
        string path = Path.GetFullPath(destination);
        if (File.Exists(path)) throw new IOException("Choose a new filename. Existing files are never replaced.");
        page.Annotations.Add(note);
        string temp = Path.Combine(Path.GetDirectoryName(path)!, ".camlab-note-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                document.Save(stream, closeStream: false);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: false);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
