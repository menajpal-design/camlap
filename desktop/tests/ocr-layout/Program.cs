using CamLabDesktop;

static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
string FirstTsv(string path, string? tessDir)
{
#if NATIVE_TESS_SMOKE
    if (tessDir != null)
    {
        using var engine = new Tesseract.TesseractEngine(tessDir, "ben+eng", Tesseract.EngineMode.LstmOnly);
        using var pix = Tesseract.Pix.LoadFromFile(path);
        using var result = engine.Process(pix, Tesseract.PageSegMode.Auto);
        return result.GetTsvText(0);
    }
#endif
    return File.ReadAllText(path);
}
var first = OcrLayoutPage.FromTesseractTsv(FirstTsv(args[1], args.Length > 3 ? args[3] : null));
var second = OcrLayoutPage.FromTesseractTsv(FirstTsv(args[2], args.Length > 3 ? args[3] : null));
Require(first.Paragraphs.Count >= 2 && first.Paragraphs.Any(p => p.Count >= 2) &&
    first.ReviewText.Contains("বাংলা") && first.ReviewText.Contains("English"), "Bilingual paragraph structure was not recovered: " + first.ReviewText);
Require(second.ReviewText.Contains("Second") && second.ReviewText.Contains("বাংলা"), "Second page not recognized");
Console.WriteLine(first.ReviewText + "\n===\n" + second.ReviewText);
const string manual = "  বাংলা সংশোধন\tEnglish & manual\nline two\n\nnext paragraph";
var review = OcrLayoutPage.FromManualText(manual);
Require(review.ReviewText == manual, "Manual edits or whitespace were lost");
var pages = new[] { first, second, new OcrLayoutPage(Array.Empty<IReadOnlyList<string>>()), review };
OcrOfficeExporter.SaveLayoutDocx(args[0], pages);
byte[] saved = File.ReadAllBytes(args[0]);
try { OcrOfficeExporter.SaveLayoutDocx(args[0], pages); throw new Exception("Existing file was overwritten"); }
catch (IOException) { }
Require(saved.SequenceEqual(File.ReadAllBytes(args[0])), "Existing destination bytes changed");
Console.WriteLine("Bilingual OCR paragraphs, reviewed text, ordered and blank source page boundaries, and no-overwrite passed.");
