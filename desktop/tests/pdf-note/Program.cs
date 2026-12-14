using CamLabDesktop;
using PdfSharp.Pdf.IO;
using System.Security.Cryptography;

static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
if (args[0] == "--rotation")
{
    string folder = args[1];
    string sourcePath = Path.Combine(folder, "rotation-source.pdf");
    string originalHash = Hash(sourcePath);
    foreach (bool clockwise in new[] { true, false })
    {
        string destination = Path.Combine(folder, clockwise ? "clockwise.pdf" : "counterclockwise.pdf");
        using var stream = File.OpenRead(sourcePath);
        using var document = PdfStickyNote.OpenForCopy(stream);
        try { PdfStickyNote.SaveRotatedCopy(document, 2, clockwise, sourcePath); throw new Exception("Source could be overwritten."); }
        catch (IOException) { }
        PdfStickyNote.SaveRotatedCopy(document, 2, clockwise, destination);
        string hash = Hash(destination);
        using var duplicateStream = File.OpenRead(sourcePath);
        using var duplicate = PdfStickyNote.OpenForCopy(duplicateStream);
        try { PdfStickyNote.SaveRotatedCopy(duplicate, 2, clockwise, destination); throw new Exception("Existing target could be overwritten."); }
        catch (IOException) { }
        if (Hash(destination) != hash || Hash(sourcePath) != originalHash) throw new Exception("Existing bytes changed.");
    }
    foreach (string mode in new[] { "locked", "owner-only", "form", "signature-field", "cert-marker", "action-marker", "nested-action", "ambiguous-rotation" })
    {
        string path = Path.Combine(folder, mode + ".pdf"), destination = Path.Combine(folder, mode + "-bad-output.pdf");
        string hash = Hash(path);
        using var stream = File.OpenRead(path);
        try
        {
            using var document = PdfStickyNote.OpenForCopy(stream);
            PdfStickyNote.SaveRotatedCopy(document, 1, true, destination);
            throw new Exception("Unsupported input accepted: " + mode);
        }
        catch (Exception ex) when (ex is PdfReaderException or NotSupportedException) { }
        if (File.Exists(destination) || Hash(path) != hash) throw new Exception("Refused file or destination was touched.");
    }
    Console.WriteLine("PDF rotation: new copies only; source and prior outputs preserved; locked, signed, form and active inputs refused.");
    return;
}
string source = args[0], output = args[1], before = Hash(source);
using (var stream = File.OpenRead(source))
using (var document = PdfStickyNote.OpenForCopy(stream))
    PdfStickyNote.SaveNewCopy(document, 2, "বাংলা note — test only", true, output);
if (Hash(source) != before) throw new Exception("Source changed.");
using (var stream = File.OpenRead(source))
using (var document = PdfStickyNote.OpenForCopy(stream))
{
    try { PdfStickyNote.SaveNewCopy(document, 2, "test", false, source); throw new Exception("Overwrite accepted."); }
    catch (IOException) { }
}
foreach (var path in args.Skip(2))
{
    using var stream = File.OpenRead(path);
    try { using var document = PdfStickyNote.OpenForCopy(stream); throw new Exception("Signed/encrypted/form input accepted: " + path); }
    catch (Exception ex) when (ex is PdfReaderException or NotSupportedException) { }
}
if (Hash(source) != before) throw new Exception("Source changed by failed write.");
Console.WriteLine("PDF note export, source preservation, overwrite rejection, and unsupported input rejection passed.");
