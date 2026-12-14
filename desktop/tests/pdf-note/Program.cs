using CamLabDesktop;
using PdfSharp.Pdf.IO;
using System.Security.Cryptography;

static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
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
