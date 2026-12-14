using System.Drawing;
using CamLabDesktop;

static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
const int w = 320, h = 400;
byte[] source = new byte[w * h * 4];
var protectedSamples = new List<int>();
void Set(int x, int y, byte b, byte g, byte r, bool protect = false)
{
    int p = (y * w + x) * 4;
    source[p] = b; source[p + 1] = g; source[p + 2] = r; source[p + 3] = 255;
    if (protect) protectedSamples.Add(p);
}
for (int y = 0; y < h; y++)
for (int x = 0; x < w; x++)
{
    Set(x, y, 190, 179, 155);
    if (x >= 105 && x <= 214 && y >= 65 && y < 215)
        Set(x, y, 95, 137, 183, protect: true);
    if (x >= 105 && x <= 214 && y >= 65 && y < 93)
        Set(x, y, 30, 28, 29, protect: true); // hair
    if (x >= 115 && x <= 207 && y >= 143 && y < 149)
        Set(x, y, 37, 36, 49, protect: true); // facial features
    // Coat is exactly backdrop colored and touches the lower image border; must stay opaque.
    if (x is >= 54 and <= 266 && y >= 266) Set(x, y, 190, 179, 155, protect: true);
}
// An isolated backdrop-colored region is enclosed by a contrasting frame; no color-only hole punch.
for (int y = 110; y < 142; y++)
for (int x = 24; x < 52; x++)
    if (x is < 28 or > 47 || y is < 114 or > 137) Set(x, y, 30, 35, 40);
Point[] outline =
{
    new(105, 55), new(214, 55), new(229, 218), new(264, 247),
    new(277, 399), new(43, 399), new(53, 247), new(91, 218)
};
byte[] before = (byte[])source.Clone();
byte[] cut = ProtectedPassportBackdrop.CreateCutout(source, w, h, outline, out int removed)!;
Check(cut != null && removed > 50_000, "Expected substantial solid background replacement.");
Check(source.SequenceEqual(before), "Source modified.");
foreach (int i in protectedSamples)
    Check(cut!.AsSpan(i, 4).SequenceEqual(before.AsSpan(i, 4)), "Face/hair/coat pixel changed.");
Check(cut![(124 * w + 35) * 4 + 3] == 255, "Enclosed matching object was punched through.");
Check(cut![(38 * w + 45) * 4 + 3] == 0, "Outer background not cut.");
for (int i = 0; i < before.Length; i += 4)
    Check(before.AsSpan(i, 3).SequenceEqual(cut!.AsSpan(i, 3)), "RGB was recolored.");
var mixed = (byte[])source.Clone();
for (int y = 0; y < 30; y++)
for (int x = 1; x < w / 2; x++)
    mixed[(y * w + x) * 4] = 12;
Check(ProtectedPassportBackdrop.CreateCutout(mixed, w, h, outline, out _) == null, "Mixed background accepted.");
Check(ProtectedPassportBackdrop.CreateCutout(source, w, h, new[] { new Point(2, 40), new Point(80, 40), new Point(40, 100) }, out _) == null,
    "Tiny/off-center protection accepted.");
try
{
    ProtectedPassportBackdrop.CreateCutout(source, w, h, new[] { new Point(55, 80), new Point(265, 340), new Point(265, 80), new Point(55, 340) }, out _);
    throw new Exception("Self-intersecting polygon accepted");
}
catch (ArgumentException) { }
Console.WriteLine($"Passport backdrop: {removed} exposed backdrop pixels removed; {protectedSamples.Count} protected mark samples unchanged; mixed/backless and crossing selections refused.");

#if NATIVE_PORTRAIT
using var bitmap = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
for (int y = 0; y < h; y++)
for (int x = 0; x < w; x++)
{
    int p = (y * w + x) * 4;
    bitmap.SetPixel(x, y, Color.FromArgb(255, source[p + 2], source[p + 1], source[p]));
}
using var mask = ProtectedPassportBackdropBitmap.Create(bitmap, outline, out int nativeCount) ?? throw new Exception("Native adapter refused safe backdrop");
Check(removed == nativeCount, "Native mask differs");
for (int y = 0; y < h; y++)
for (int x = 0; x < w; x++)
{
    int p = (y * w + x) * 4;
    if (cut![p + 3] == 255) Check(mask.GetPixel(x, y) == bitmap.GetPixel(x, y), "Opaque native mask pixel differs");
    else Check(mask.GetPixel(x, y).A == 0, "Native mask failed transparency");
}
var frame = new PortraitAnalysis { CenterX = 160, CrownY = 44, ChinY = 260, FaceWidth = 109 };
Color backdrop = Color.FromArgb(9, 33, 173);
using var rendered = NativeEngine.RenderPassportPhoto(bitmap, frame, w, h, 1, 0, 0, 1, backdrop, true, mask);
using var originalRender = NativeEngine.RenderPassportPhoto(bitmap, frame, w, h, 1, 0, 0, 0, backdrop, false);
Check(rendered.GetPixel(35, 43).ToArgb() == backdrop.ToArgb(), "Custom color not rendered");
foreach (var point in new[] { new Point(170, 115), new Point(160, 300), new Point(160, 360) })
    Check(rendered.GetPixel(point.X, point.Y).ToArgb() == originalRender.GetPixel(point.X, point.Y).ToArgb(), "Face or clothing compositing changed");
Console.WriteLine("GDI+ expected mask, native custom backdrop render, and suit exclusion passed.");
#endif
