using CamLabDesktop;
#if NATIVE_SHADOW
using System.Drawing.Imaging;
#endif

const int width = 320, height = 220;
byte[] original = new byte[width * height * 4];
void Set(int x, int y, byte b, byte g, byte r, byte alpha = 255)
{
    int i = (y * width + x) * 4;
    original[i] = b; original[i + 1] = g; original[i + 2] = r; original[i + 3] = alpha;
}
static void Check(bool value, string cause) { if (!value) throw new Exception(cause); }
for (int y = 0; y < height; y++)
for (int x = 0; x < width; x++)
{
    byte paper = x is >= 30 and < 240 ? (byte)196 : (byte)248;
    Set(x, y, paper, paper, paper);
}
var protectedPixels = new List<(int X, int Y)>();
void Mark(int x, int y, byte b, byte g, byte r, byte a = 255)
{ Set(x, y, b, g, r, a); protectedPixels.Add((x, y)); }
// A shared headline and downstroke/loop marks, approximating handwritten Bengali contours.
for (int x = 65; x < 174; x++)
    for (int y = 75; y < 78; y++) Mark(x, y, 29, 26, 22);
for (int x = 70; x < 170; x++)
{
    int y = 88 + (int)Math.Round(12 * Math.Sin((x - 70) / 5d));
    Mark(x, y, 32, 29, 25); Mark(x, y + 1, 42, 40, 39);
}
// Mid-gray pencil is eligible by brightness but must be protected by surrounding paper.
for (int x = 56; x < 164; x++) Mark(x, 129 + (x % 14) / 4, 178, 178, 178);
// A bright red outline stamp and a transparent synthetic pixel.
for (int y = 100; y < 150; y++)
for (int x = 179; x < 217; x++)
    if (x is 179 or 216 || y is 100 or 149) Mark(x, y, 170, 175, 232);
Mark(95, 144, 197, 197, 197, 80);
// A separate opaque dark obstruction outside the selected shadow.
for (int y = 35; y < 156; y++)
for (int x = 245; x < 306; x++) Set(x, y, 35, 47, 72);

byte[] Crop(ManualPaperShadow.Region r)
{
    var buffer = new byte[r.Width * r.Height * 4];
    for (int y = 0; y < r.Height; y++)
        Array.Copy(original, ((r.Y + y) * width + r.X) * 4, buffer, y * r.Width * 4, r.Width * 4);
    return buffer;
}
var area = ManualPaperShadow.FromPercent(width, height, 12.5m, 18.18m, 72.5m, 77.27m);
Check(area == new ManualPaperShadow.Region(40, 40, 192, 130), "Percent selection mapped incorrectly");
byte[] originalCopy = (byte[])original.Clone(), cut = Crop(area), cutCopy = (byte[])cut.Clone();
var lifted = ManualPaperShadow.Lift(cut, area.Width, area.Height, out int count)!;
Check(lifted != null && count > 18_000, $"Too few paper pixels corrected: {count}");
Check(cut.SequenceEqual(cutCopy) && original.SequenceEqual(originalCopy), "Source pixel data mutated.");
byte[] expected = (byte[])original.Clone();
for (int y = 0; y < area.Height; y++)
    Array.Copy(lifted!, y * area.Width * 4, expected, ((area.Y + y) * width + area.X) * 4, area.Width * 4);
foreach ((int x, int y) in protectedPixels)
{
    int i = (y * width + x) * 4;
    Check(original.AsSpan(i, 4).SequenceEqual(expected.AsSpan(i, 4)), $"Protected pixel changed at {x},{y}.");
}
Check(expected[(48 * width + 220) * 4] > 215 && expected[(65 * width + 210) * 4] >= 228, "Paper wasn't lifted enough.");
Check(expected[(40 * width + 220) * 4] == 196, "Hard boundary.");
var blocker = new ManualPaperShadow.Region(250, 44, 45, 100);
Check(ManualPaperShadow.Lift(Crop(blocker), blocker.Width, blocker.Height, out int refused) == null && refused == 0,
    "Opaque obstruction should not be inferred or modified.");
byte[] transparent = new byte[40 * 40 * 4];
Check(ManualPaperShadow.Lift(transparent, 40, 40, out _) == null, "Transparent background accepted.");
Check(!ManualPaperShadow.ValidSize(10, 200) && !ManualPaperShadow.ValidSize(2048, 2048), "Invalid selection bounds accepted.");
Console.WriteLine($"Manual shadow: {count} paper pixels lifted; {protectedPixels.Count} protected ink, pencil, stamp and alpha pixels unchanged; blocker refused.");

#if NATIVE_SHADOW
using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
for (int y = 0; y < height; y++)
for (int x = 0; x < width; x++)
{
    int i = (y * width + x) * 4;
    bitmap.SetPixel(x, y, Color.FromArgb(original[i + 3], original[i + 2], original[i + 1], original[i]));
}
using var repaired = ManualPaperShadowBitmap.CreateCopy(bitmap, area, out int nativeCount) ?? throw new Exception("Native copy refused");
Check(nativeCount == count, "Native count differs from the portable kernel");
ManualPaperShadowBitmap.SavePngNewCopy(repaired, args.Single());
using var png = new Bitmap(args.Single());
for (int y = 0; y < height; y++)
for (int x = 0; x < width; x++)
{
    int i = (y * width + x) * 4;
    Check(png.GetPixel(x, y) == Color.FromArgb(expected[i + 3], expected[i + 2], expected[i + 1], expected[i]), "Native PNG differs from expected pixel");
    Check(bitmap.GetPixel(x, y) == Color.FromArgb(original[i + 3], original[i + 2], original[i + 1], original[i]), "Native source changed");
}
try { ManualPaperShadowBitmap.SavePngNewCopy(repaired, args.Single()); throw new Exception("Existing file could be overwritten"); }
catch (IOException) { }
Console.WriteLine("Native adapter matches all expected pixels in decoded PNG; original and destination protections passed.");
#endif
