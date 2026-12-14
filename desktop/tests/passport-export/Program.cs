using CamLabDesktop;
#if NATIVE_PASSPORT_EXPORT
using System.Drawing.Imaging;
using System.Security.Cryptography;
#endif

static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
Check(PassportSingleDensity.Dimensions(35, 45, 72) == (99, 128), "72-DPI dimensions");
Check(PassportSingleDensity.Dimensions(35, 45, 600) == (827, 1063), "600-DPI dimensions");
foreach (var (width, height, dpi) in new[] { (35, 45, 71), (35, 45, 601), (250, 250, 600) })
{
    try { PassportSingleDensity.Dimensions(width, height, dpi); throw new Exception("Invalid request accepted"); }
    catch (ArgumentException) { }
}
if (args.Length > 0)
{
    string output = args[0];
    byte[] png = PassportSingleDensity.TagPng(File.ReadAllBytes(Path.Combine(output, "base.png")), 600);
    byte[] jpeg = PassportSingleDensity.TagJpeg(File.ReadAllBytes(Path.Combine(output, "base.jpg")), 72);
    File.WriteAllBytes(Path.Combine(output, "metadata.png"), png);
    File.WriteAllBytes(Path.Combine(output, "metadata.jpg"), jpeg);
}
Console.WriteLine("Passport DPI pixel sizes, bounds and metadata stamping passed.");

#if NATIVE_PASSPORT_EXPORT
string folder = args[0], originalPath = Path.Combine(folder, "source.png");
using (var source = new Bitmap(2100, 2300, PixelFormat.Format32bppArgb))
{
    var rng = new Random(117);
    var bits = source.LockBits(new Rectangle(0, 0, source.Width, source.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
    try
    {
        int[] row = new int[source.Width];
        for (int y = 0; y < source.Height; y++)
        {
            for (int x = 0; x < source.Width; x++)
                row[x] = unchecked((int)0xff000000) | (y > 1450 && x > 300 && x < 1800 ? 0x2970cb : rng.Next(0x1000000));
            System.Runtime.InteropServices.Marshal.Copy(row, 0, IntPtr.Add(bits.Scan0, y * bits.Stride), row.Length);
        }
    }
    finally { source.UnlockBits(bits); }
    source.Save(originalPath, ImageFormat.Png);
}
static byte[] Hash(string file) => SHA256.HashData(File.ReadAllBytes(file));
byte[] hash = Hash(originalPath);
var snapshot = PassportOriginalSource.Capture(originalPath);
using var preview = snapshot.Decode(0, 1600);
using var full = snapshot.Decode(0);
Check(full.Width == 2100 && full.Height == 2300 && preview.Height == 1600, "Expected original vs preview decode sizes");
using var turned = snapshot.Decode(1);
Check(turned.Width == 2300 && turned.Height == 2100, "Original rotation didn't follow studio state");
var frame = new PortraitAnalysis { CenterX = preview.Width / 2f, CrownY = preview.Height * .11f, ChinY = preview.Height * .65f };
PassportSingleExport.Prepared Export(int dpi, bool jpeg, int? cap)
{
    var size = PassportSingleDensity.Dimensions(35, 45, dpi);
    return PassportSingleExport.RenderAndEncode(snapshot, 0, preview.Width, preview.Height, frame, 1, 0, 0,
        0, Color.White, null, 413, 531, size.Width, size.Height, dpi, jpeg, cap);
}
var lossless = Export(600, false, null);
var pngPath = Path.Combine(folder, "native-600.png");
PassportSingleExport.SaveNew(lossless, pngPath, originalPath);
var high = Export(600, true, null);
int limit = high.Bytes.Length / 1024 - 5;
Check(limit > 5, "Fixture cannot exercise compression");
var capped = Export(600, true, limit);
Check(capped.Bytes.Length <= limit * 1024 && capped.Quality < high.Quality && !capped.Upsampled, "JPEG cap or DPI failed");
PassportSingleExport.SaveNew(capped, Path.Combine(folder, "native-600-capped.jpg"), originalPath);
PassportSingleExport.SaveNew(Export(72, true, null), Path.Combine(folder, "native-72.jpg"), originalPath);
File.WriteAllText(Path.Combine(folder, "cap.txt"), limit.ToString(System.Globalization.CultureInfo.InvariantCulture));
foreach (bool jpeg in new[] { false, true })
{
    try { Export(600, jpeg, 1); throw new Exception("Impossible cap accepted"); }
    catch (InvalidOperationException) { }
}
Check(!Directory.EnumerateFiles(folder, "*impossible*").Any(), "Impossible cap left output");
foreach (string same in new[] { pngPath, originalPath })
{
    try { PassportSingleExport.SaveNew(lossless, same, originalPath); throw new Exception("Overwrite accepted"); }
    catch (IOException) { }
}
Check(hash.SequenceEqual(Hash(originalPath)), "Source bytes changed");
Console.WriteLine($"Native export: {lossless.Bytes.Length} PNG bytes; {capped.Bytes.Length}/{limit*1024} capped JPEG bytes at quality {capped.Quality}; original unchanged.");
#endif
