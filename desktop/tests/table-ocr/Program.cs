using CamLabDesktop;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
#if WINDOWS
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
#endif

string? OutputOption(string name)
{
    int i = Array.IndexOf(args, name);
    return i < 0 ? null : i < args.Length - 1 ? args[i + 1] : throw new ArgumentException(name);
}
string? output = OutputOption("--out");
string working = output ?? Path.Combine(Path.GetTempPath(), "camlab-table-smoke-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(working);
try
{
    Run(working, OutputOption("--tessdata"));
}
finally
{
    if (output is null) Directory.Delete(working, recursive: true);
}
return;

static void Run(string working, string? models)
{
    int w = Fixture.Width, h = Fixture.Height;
    int[] columns = [80, 320, 625, 905], rows = [72, 242, 398, 568];
    byte[] borderless = new byte[w * h];
    using (var compressed = new MemoryStream(Convert.FromBase64String(Fixture.Raster)))
    using (var stream = new ZLibStream(compressed, CompressionMode.Decompress))
        stream.ReadExactly(borderless);
    byte[] ruled = (byte[])borderless.Clone();
    foreach (int y in rows) Horizontal(ruled, w, y, columns[0], columns[^1], ink: 28);
    foreach (int x in columns) Vertical(ruled, w, x, rows[0], rows[^1], ink: 28);

    var proof = RuledTableGrid.Detect(ruled, w, h) ?? throw new Exception("Fixture grid has no proof");
    Need(proof.RowCount == 3 && proof.ColumnCount == 3, "Wrong table dimensions");
    for (int r = 0; r < proof.RowCount; r++)
        for (int c = 0; c < proof.ColumnCount; c++)
        {
            var cell = proof.Cell(r, c);
            // Expected inset excludes each 3-pixel rule plus its safety padding.
            Need(cell.X == columns[c] + 4 && cell.Y == rows[r] + 4 &&
                cell.X + cell.Width == columns[c + 1] - 3 && cell.Y + cell.Height == rows[r + 1] - 3, "Wrong geometric ROI");
            Need(proof.HasVisibleInk(ruled, w, cell) == (r != 2 || c != 2), "Wrong blank/ink cell position");
        }
    Need(RuledTableGrid.Detect(borderless, w, h) == null, "Guessed a borderless table");
    var merged = (byte[])ruled.Clone();
    for (int y = rows[0] + 3; y < rows[1] - 3; y++)
        Array.Copy(borderless, y * w + columns[1] - 1, merged, y * w + columns[1] - 1, 3);
    Need(RuledTableGrid.Detect(merged, w, h) == null, "Guessed a merged-cell grid even though one divider was incomplete");
    var hole = (byte[])ruled.Clone();
    for (int y = 302; y < 318; y++)
        Array.Copy(borderless, y * w + columns[0] - 1, hole, y * w + columns[0] - 1, 3);
    Need(RuledTableGrid.Detect(hole, w, h) == null, "Guessed an outer edge across a sustained gap");
    var skewed = Enumerable.Repeat((byte)250, w * h).ToArray();
    for (int y = 0; y < h; y++)
    {
        int shift = y / 22;
        Array.Copy(ruled, y * w, skewed, y * w + shift, w - shift);
    }
    Need(RuledTableGrid.Detect(skewed, w, h) == null, "Guessed a slanted table");
    var nearMiss = (byte[])ruled.Clone();
    Vertical(nearMiss, w, 612, rows[1], rows[2], ink: 22);
    Need(RuledTableGrid.Detect(nearMiss, w, h) == null, "Ignored an ambiguous partial divider");

    IReadOnlyList<string>[] cells =
    [
        ["বাংলা", "English", "Numbers"],
        ["চাল", "=SUM(1,2)", "০০১২৩"],
        ["দাম", "_x0041_ & Price", ""]
    ];
    string file = Path.Combine(working, "structured.xlsx");
    OcrOfficeExporter.SaveTableXlsx(file, cells);
    ValidateWorkbook(file, cells);
    byte[] prior = File.ReadAllBytes(file);
    ExpectFailure(() => OcrOfficeExporter.SaveTableXlsx(file, cells));
    Need(File.ReadAllBytes(file).SequenceEqual(prior), "Existing workbook overwritten");
    string refused = Path.Combine(working, "refused.xlsx");
    ExpectFailure(() => OcrOfficeExporter.SaveTableXlsx(refused, [new[] { "", "" }, new[] { "", "" }]));
    Need(!File.Exists(refused), "Empty result wrote a workbook");
    ExpectFailure(() => OcrOfficeExporter.SaveTableXlsx(refused, [new[] { "text", "" }, new[] { "" }]));
    Need(!File.Exists(refused), "Ragged result wrote a workbook");
    string fallback = Path.Combine(working, "text-only.xlsx");
    OcrOfficeExporter.SaveXlsx(fallback, "বাংলা\nEnglish");
    Need(File.Exists(fallback), "Plain-text XLSX fallback was lost");

    Console.WriteLine("PASS: visible rectangular grid, refusal for merged/broken/skewed/borderless shapes, and ZIP/XML proof of 3×3 editable literal cells.");
    if (models == null)
    {
        Console.WriteLine("SKIP: specify --tessdata <folder> to run the bilingual per-cell OCR check.");
        return;
    }
    string[][] recognized;
#if WINDOWS
    string nativeInput = Path.Combine(working, "bilingual-table.png");
    using (var fixture = new Bitmap(w, h, PixelFormat.Format24bppRgb))
    {
        var bitmapData = fixture.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try
        {
            var buffer = new byte[w * 3];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                    buffer[x * 3] = buffer[x * 3 + 1] = buffer[x * 3 + 2] = ruled[y * w + x];
                Marshal.Copy(buffer, 0, IntPtr.Add(bitmapData.Scan0, bitmapData.Stride * y), buffer.Length);
            }
        }
        finally { fixture.UnlockBits(bitmapData); }
        fixture.Save(nativeInput, ImageFormat.Png);
    }
    byte[] source = File.ReadAllBytes(nativeInput);
    recognized = OfflineTableOcr.Recognize(nativeInput, models);
    Need(source.SequenceEqual(File.ReadAllBytes(nativeInput)), "Windows runtime changed the source image");
    Console.WriteLine("PASS: production Windows GDI + managed Tesseract per-cell recognition.");
#else
    recognized = RunLinuxTesseract(ruled, w, proof, models, working);
    Console.WriteLine("PASS: native Linux Tesseract CLI recognized the same geometric cell crops (not a Windows runtime test).");
#endif
    Need(recognized.Length == 3 && recognized.All(line => line.Length == 3), "Wrong OCR matrix dimensions");
    Need(recognized[0][0].Normalize().Contains("বাংলা", StringComparison.Ordinal) &&
        recognized[1][0].Normalize().Contains("চাল", StringComparison.Ordinal) &&
        recognized[0][1].Contains("English", StringComparison.OrdinalIgnoreCase) &&
        recognized[1][1].Contains("Rice", StringComparison.OrdinalIgnoreCase) &&
        recognized[1][2] == "123" && recognized[2][2] == "",
        "Bilingual fixture did not read back in the expected cells: " + string.Join(" | ", recognized.SelectMany(x => x)));
    string recognizedFile = Path.Combine(working, "bilingual-recognized.xlsx");
    OcrOfficeExporter.SaveTableXlsx(recognizedFile, recognized);
    ValidateWorkbook(recognizedFile, recognized);
    Console.WriteLine("PASS: recognized Bengali/English/numbers and physically blank cell persisted in the right editable XLSX cells.");
}

#if !WINDOWS
static string[][] RunLinuxTesseract(byte[] pixels, int w, RuledTableGrid grid, string models, string working)
{
    var result = new string[grid.RowCount][];
    for (int r = 0; r < grid.RowCount; r++)
    {
        result[r] = new string[grid.ColumnCount];
        for (int c = 0; c < grid.ColumnCount; c++)
        {
            var cell = grid.Cell(r, c);
            if (!grid.HasVisibleInk(pixels, w, cell))
            {
                result[r][c] = "";
                continue;
            }
            const int pad = 8;
            int cw = cell.Width + pad * 2, ch = cell.Height + pad * 2;
            byte[] cropped = Enumerable.Repeat((byte)255, cw * ch).ToArray();
            for (int y = 0; y < cell.Height; y++)
                Array.Copy(pixels, (cell.Y + y) * w + cell.X, cropped, (pad + y) * cw + pad, cell.Width);
            string path = Path.Combine(working, $"ocr-{r}-{c}.pgm");
            using (var pgm = File.Create(path))
            {
                pgm.Write(Encoding.ASCII.GetBytes($"P5\n{cw} {ch}\n255\n"));
                pgm.Write(cropped);
            }
            var start = new ProcessStartInfo("tesseract") { UseShellExecute = false, RedirectStandardOutput = true };
            foreach (var arg in new[] { path, "stdout", "--tessdata-dir", models, "-l", "ben+eng", "--oem", "1", "--psm", "6", "--dpi", "300" })
                start.ArgumentList.Add(arg);
            using var process = Process.Start(start) ?? throw new Exception("Tesseract CLI not found");
            result[r][c] = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit();
            Need(process.ExitCode == 0 && result[r][c].Length > 0, $"Native OCR could not read a nonblank cell {r},{c}");
        }
    }
    return result;
}

#endif

static void ValidateWorkbook(string path, IReadOnlyList<IReadOnlyList<string>> expected)
{
    using var zip = ZipFile.OpenRead(path);
    using var sheet = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
    using var strings = zip.GetEntry("xl/sharedStrings.xml")!.Open();
    XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    var xml = XDocument.Load(sheet);
    var shared = XDocument.Load(strings).Descendants(ns + "si").Select(x => x.Element(ns + "t")!.Value.Replace("x005F_", "", StringComparison.Ordinal)).ToArray();
    var sheets = xml.Descendants(ns + "row").ToArray();
    Need(sheets.Length == expected.Count, "Spreadsheet row count changed");
    for (int i = 0; i < sheets.Length; i++)
    {
        var actual = sheets[i].Elements(ns + "c").ToArray();
        Need(actual.Length == expected[i].Count, "Spreadsheet column count changed");
        for (int j = 0; j < actual.Length; j++)
        {
            var cell = actual[j];
            Need((string?)cell.Attribute("t") == "s" && cell.Element(ns + "f") == null &&
                (string?)cell.Attribute("r") == $"{(char)('A' + j)}{i + 1}" &&
                shared[(int)cell.Element(ns + "v")!] == expected[i][j], "Wrong coordinates, formula enabled, or literal cell data lost");
        }
    }
}

static void Horizontal(byte[] pixels, int w, int y, int from, int to, byte ink)
{
    for (int at = y - 1; at <= y + 1; at++)
        for (int x = from - 1; x <= to + 1; x++) pixels[at * w + x] = ink;
}

static void Vertical(byte[] pixels, int w, int x, int from, int to, byte ink)
{
    for (int y = from - 1; y <= to + 1; y++)
        for (int at = x - 1; at <= x + 1; at++) pixels[y * w + at] = ink;
}

static void ExpectFailure(Action action)
{
    try { action(); }
    catch (Exception ex) when (ex is ArgumentException or IOException) { return; }
    throw new Exception("Expected recognition/export refusal");
}

static void Need(bool check, string reason)
{
    if (!check) throw new InvalidOperationException(reason);
}
