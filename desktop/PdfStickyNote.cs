using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Annotations;
using PdfSharp.Pdf.IO;

namespace CamLabDesktop;

internal static partial class PdfStickyNote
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
        if (ContainsEncryptName(bytes)) throw new NotSupportedException("Encrypted PDFs cannot be edited.");
        var document = PdfReader.Open(source, PdfDocumentOpenMode.Modify);
        try
        {
            if (document.SecuritySettings.IsEncrypted)
                throw new NotSupportedException("Encrypted PDFs cannot be edited.");
            if (document.PageCount is < 1 or > MaxPages)
                throw new NotSupportedException("Only PDFs with 1–500 pages are supported.");
            // References are covered by GetAllObjects; visit direct nested dictionaries and arrays as well.
            var pending = new Stack<PdfItem>(document.Internals.GetAllObjects());
            var visited = new HashSet<PdfItem>(ReferenceEqualityComparer.Instance);
            while (pending.TryPop(out var node))
            {
                if (node is not (PdfDictionary or PdfArray) || !visited.Add(node)) continue;
                if (visited.Count > 200_000) throw new NotSupportedException("The PDF structure is too large to edit safely.");
                if (node is PdfArray items)
                {
                    foreach (var child in items.Elements.Items)
                        if (child is PdfDictionary or PdfArray) pending.Push(child);
                    continue;
                }
                var d = (PdfDictionary)node;
                if (d.Elements.ContainsKey("/AcroForm") || d.Elements.ContainsKey("/Perms") ||
                    d.Elements.ContainsKey("/DSS") || d.Elements.ContainsKey("/ByteRange") ||
                    d.Elements.GetName("/Type") is "/Sig" or "/DocTimeStamp" ||
                    d.Elements.GetName("/FT") == "/Sig")
                    throw new NotSupportedException("Signed, certified and interactive form PDFs cannot be edited.");
                if (d.Elements.ContainsKey("/OpenAction") || d.Elements.ContainsKey("/AA") ||
                    d.Elements.ContainsKey("/JavaScript") || d.Elements.ContainsKey("/JS") ||
                    d.Elements.ContainsKey("/XFA") ||
                    d.Elements.GetName("/Subtype") is "/Widget" or "/RichMedia" or "/Movie" or "/Sound" or "/Screen" or "/3D" ||
                    d.Elements.GetName("/S") is "/JavaScript" or "/Launch" or "/Rendition" or "/SubmitForm" or "/ImportData")
                    throw new NotSupportedException("PDFs with automatic actions, scripts, or interactive media cannot be edited.");
                foreach (var child in d.Elements.Values)
                    if (child is PdfDictionary or PdfArray) pending.Push(child);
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
        WriteSeparateCopy(document, destination, () => page.Annotations.Add(note));
    }

    internal static void SaveRotatedCopy(PdfDocument document, int pageNumber, bool clockwise, string destination)
    {
        if (pageNumber < 1 || pageNumber > document.PageCount)
            throw new ArgumentOutOfRangeException(nameof(pageNumber));
        // PDFsharp flattens the page tree when opening. An explicit null may mask
        // inherited rotation during that read, so refuse instead of guessing orientation.
        foreach (PdfPage target in document.Pages)
            if (target.Elements["/Rotate"] is PdfNull)
                throw new NotSupportedException("PDF pages with ambiguous explicit null rotation are not supported.");
        var page = document.Pages[pageNumber - 1];
        int current = page.Rotate;
        if (current % 90 != 0)
            throw new NotSupportedException("The source page has an unsupported rotation value.");
        // PDF /Rotate is measured clockwise. The contents, boxes, fonts and annotations
        // retain their original coordinates; readers apply the page rotation natively.
        int normalized = ((current % 360) + 360) % 360;
        int rotation = (normalized + (clockwise ? 90 : 270)) % 360;
        WriteSeparateCopy(document, destination, () => page.Rotate = rotation);
    }

    private static void WriteSeparateCopy(PdfDocument document, string destination, Action edit)
    {
        // Never open an existing destination for writing, including aliases of the source.
        string path = Path.GetFullPath(destination);
        if (!string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Use a .pdf filename.");
        if (File.Exists(path)) throw new IOException("Choose a new filename. Existing files are never replaced.");
        string temp = Path.Combine(Path.GetDirectoryName(path)!, ".camlab-pdf-" + Guid.NewGuid().ToString("N") + ".tmp");
        bool ownsTemp = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                ownsTemp = true;
                edit();
                document.Save(stream, closeStream: false);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: false);
        }
        finally
        {
            if (ownsTemp)
            {
                try { File.Delete(temp); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
