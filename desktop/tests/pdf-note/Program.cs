using CamLabDesktop;
using PdfSharp.Pdf.IO;
using System.Security.Cryptography;

static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
if (args[0] == "--preview-policy")
{
    string folder = args[1], sourcePath = Path.Combine(folder, "source.pdf");
    byte[] bytes = File.ReadAllBytes(sourcePath);
    string outside = Path.Combine(folder, "snapshot-mutation.pdf");
    File.Copy(sourcePath, outside);
    var snapshot = PdfHighlightSnapshot.Capture(outside, PdfStickyNote.MaxBytes);
    File.WriteAllText(outside, "Changed after snapshot, not a PDF.");
    using var initial = snapshot.OpenRead();
    using var document = PdfStickyNote.OpenForCopy(initial);
    if (document.PageCount != 2 || !PdfStickyNote.IsSelfContainedForPreview(document))
        throw new Exception("Valid captured PDF could not be vetted for preview.");
    using (var again = snapshot.OpenRead())
    {
        byte[] loaded = new byte[bytes.Length];
        again.ReadExactly(loaded);
        if (again.CanWrite || !loaded.SequenceEqual(bytes)) throw new Exception("Preview and validated bytes were not the same unmodifiable snapshot.");
    }
    var geometry = PdfStickyNote.GetHighlightPageGeometry(document, 2);
    var shape = PdfPreviewGeometry.Size(geometry.Width, geometry.Height);
    if (shape != (817, 960)) throw new Exception("Unexpected crop fit shape.");
    // Actual native stand-alone witness on Windows build 26100, source crop [90 210 450 470].
    var witnessCrop = new PdfStickyNote.PageGeometry(90, 210, 450, 470);
    var witnessMedia = new PdfStickyNote.PageGeometry(0, 0, 600, 800);
    var witness = new PdfPreviewGeometry.NativeViewport(480, 346.66668701171875,
        new(120, 280, 480, 346.66668701171875), new(0, 0, 800, 1066.666748046875));
    if (!PdfPreviewGeometry.MatchesViewport(witnessCrop, witnessMedia, witness))
        throw new Exception("Verified WinRT offset CropBox rejected.");
    foreach (var bad in new[]
    {
        witness with { Crop = witness.Crop with { Y = 440 } }, // Former erroneous top-origin metadata interpretation.
        witness with { Crop = witness.Crop with { X = 126 } },
        witness with { Crop = witness.Crop with { Height = 348 } },
        witness with { Media = witness.Media with { Width = 790 } },
        witness with { PageHeight = double.NaN }
    })
        if (PdfPreviewGeometry.MatchesViewport(witnessCrop, witnessMedia, bad))
            throw new Exception("Unverified native viewport accepted.");
    byte[] header = new byte[24];
    new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }.CopyTo(header, 0);
    "IHDR"u8.CopyTo(header.AsSpan(12));
    System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(16), (uint)shape.Width);
    System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(20), (uint)shape.Height);
    PdfPreviewGeometry.ValidatePngHeader(header, shape.Width, shape.Height);
    try { PdfPreviewGeometry.ValidatePngHeader(header, 1, 1); throw new Exception("Wrong PNG viewport was accepted."); }
    catch (InvalidDataException) { }
    try { PdfPreviewGeometry.Size(3500, 200); throw new Exception("Excessive page geometry was accepted."); }
    catch (NotSupportedException) { }
    try { PdfHighlightSnapshot.Capture(sourcePath, bytes.Length - 1); throw new Exception("Oversize input accepted."); }
    catch (InvalidDataException) { }
    using (var external = File.OpenRead(Path.Combine(folder, "preview-external.pdf")))
    using (var externalDoc = PdfStickyNote.OpenForCopy(external))
        if (PdfStickyNote.IsSelfContainedForPreview(externalDoc)) throw new Exception("External reference did not fall back to schematic.");
    if (!File.ReadAllBytes(sourcePath).SequenceEqual(bytes)) throw new Exception("Source changed during preview preparation.");
    Console.WriteLine("Immutable same-bytes snapshot, PNG bounds, crop fit, and external-reference fallback passed.");
    return;
}
if (args[0] == "--reorder")
{
    string folder = args[1], sourcePath = Path.Combine(folder, "reorder-source.pdf");
    string hash = Hash(sourcePath);
    foreach (var (from, to, name, plan) in new[]
    {
        (1, 3, "reordered.pdf", new[] { 2, 3, 1 }),
        (3, 1, "reordered-back.pdf", new[] { 3, 1, 2 })
    })
    {
        if (!PdfStickyNote.PlannedOrder(3, from, to).SequenceEqual(plan)) throw new Exception("Wrong proposed order.");
        using var s1 = File.OpenRead(sourcePath);
        using var d1 = PdfStickyNote.OpenForCopy(s1);
        if (from == 1)
        {
            try { PdfStickyNote.SaveReorderedCopy(d1, 1, 1, Path.Combine(folder, "bad.pdf")); throw new Exception("No-op accepted."); }
            catch (ArgumentException) { }
            try { PdfStickyNote.SaveReorderedCopy(d1, from, to, sourcePath); throw new Exception("Source overwrite accepted."); }
            catch (IOException) { }
        }
        string destination = Path.Combine(folder, name);
        PdfStickyNote.SaveReorderedCopy(d1, from, to, destination);
        string written = Hash(destination);
        using var s2 = File.OpenRead(sourcePath);
        using var d2 = PdfStickyNote.OpenForCopy(s2);
        try { PdfStickyNote.SaveReorderedCopy(d2, from, to, destination); throw new Exception("Destination overwrite accepted."); }
        catch (IOException) { }
        if (Hash(destination) != written || Hash(sourcePath) != hash) throw new Exception("Existing PDF bytes changed.");
    }
    foreach (string file in new[] { "locked", "owner-only", "form", "signature-field", "cert-marker", "action-marker",
        "nested-action", "reorder-outline", "reorder-link", "reorder-named", "reorder-labels", "reorder-other-annotation" })
    {
        string input = Path.Combine(folder, file + ".pdf"), denied = Path.Combine(folder, file + "-reorder-denied.pdf");
        string inputHash = Hash(input);
        try
        {
            using var stream = File.OpenRead(input);
            using var doc = PdfStickyNote.OpenForCopy(stream);
            PdfStickyNote.SaveReorderedCopy(doc, 1, 2, denied);
            throw new Exception("Unsupported input passed: " + file);
        }
        catch (Exception ex) when (ex is NotSupportedException or PdfReaderException) { }
        if (File.Exists(denied) || Hash(input) != inputHash) throw new Exception("Refused route changed a file.");
    }
    Console.WriteLine("Native PDF reorder and refusals passed; sources and preexisting targets unchanged.");
    return;
}
if (args[0] == "--highlight")
{
    string folder = args[1], sourcePath = Path.Combine(folder, "source.pdf"),
        destination = Path.Combine(folder, "highlighted.pdf");
    var area = new PdfStickyNote.RegionPercent(5, 10, 75, 15);
    var sourceHash = Hash(sourcePath);
    using (var stream = File.OpenRead(sourcePath))
    using (var document = PdfStickyNote.OpenForCopy(stream))
    {
        var page = PdfStickyNote.GetHighlightPageGeometry(document, 2);
        if (page != new PdfStickyNote.PageGeometry(10, 40, 380, 475))
            throw new Exception("Wrong visible box before mapping.");
        var rect = PdfStickyNote.MapHighlightRegion(page, area);
        if (rect != new PdfStickyNote.PageGeometry(28.5, 409.75, 287.5, 431.5))
            throw new Exception("Incorrect crop-offset or Y-axis coordinate mapping.");
        foreach (var invalid in new[] { new PdfStickyNote.RegionPercent(-1, 0, 25, 30),
            new PdfStickyNote.RegionPercent(60, 5, 40, 20), new PdfStickyNote.RegionPercent(10, 10, 10.1m, 11) })
        {
            try { PdfStickyNote.SaveHighlightCopy(document, 2, invalid, destination); throw new Exception("Invalid area accepted"); }
            catch (ArgumentException) { }
            if (File.Exists(destination)) throw new Exception("Invalid region created an output copy.");
        }
        try { PdfStickyNote.SaveHighlightCopy(document, 3, area, destination); throw new Exception("Invalid page accepted"); }
        catch (ArgumentOutOfRangeException) { }
        try { PdfStickyNote.SaveHighlightCopy(document, 2, area, sourcePath); throw new Exception("Existing source overwritten"); }
        catch (IOException) { }
        PdfStickyNote.SaveHighlightCopy(document, 2, area, destination);
    }
    var copyHash = Hash(destination);
    using (var stream = File.OpenRead(sourcePath))
    using (var document = PdfStickyNote.OpenForCopy(stream))
    {
        try { PdfStickyNote.SaveHighlightCopy(document, 2, area, destination); throw new Exception("Existing copy overwritten"); }
        catch (IOException) { }
    }
    if (Hash(sourcePath) != sourceHash || Hash(destination) != copyHash) throw new Exception("Existing bytes changed.");
    foreach (string mode in new[] { "locked", "owner-only", "form", "signature-field", "cert-marker", "action-marker", "nested-action",
        "rotation-source", "ambiguous-rotation", "user-unit", "out-of-media-crop" })
    {
        string path = Path.Combine(folder, mode + ".pdf"), denied = Path.Combine(folder, mode + "-highlight-denied.pdf");
        string hash = Hash(path);
        using var stream = File.OpenRead(path);
        try
        {
            using var document = PdfStickyNote.OpenForCopy(stream);
            PdfStickyNote.SaveHighlightCopy(document, 2, area, denied);
            throw new Exception("Unsupported input accepted: " + mode);
        }
        catch (Exception ex) when (ex is PdfReaderException or NotSupportedException) { }
        if (File.Exists(denied) || Hash(path) != hash) throw new Exception("Denied input generated output or altered bytes.");
    }
    Console.WriteLine("PDF highlight mapped to cropped page; source/copy immutability, invalid-area, active, signed, encrypted and transformed refusals passed.");
    return;
}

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
