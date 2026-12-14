using CamLabDesktop;

static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
static void Reject(PassportPrintPdf.Settings s)
{
    try { PassportPrintPdf.Calculate(s); }
    catch (ArgumentException) { return; }
    throw new Exception("An impossible layout was accepted.");
}
var settings = new PassportPrintPdf.Settings();
var sheet = PassportPrintPdf.Calculate(settings);
Assert(settings.Width / 25.4m == 1.48m && settings.Height / 25.4m == 1.98m, "Wrong physical size");
Assert(sheet.Tiles.Length == 12 && sheet.Marks.Length == 96, "Wrong tile or cut count");
for (int i = 1; i < 4; i++)
    Assert(Math.Abs((sheet.Tiles[i].X - sheet.Tiles[i - 1].X) - (sheet.Tiles[1].X - sheet.Tiles[0].X)) < .000000001m, "Uneven spacing");
Assert(Math.Abs(sheet.Tiles[3].X + settings.Width + settings.HorizontalMargin - 297m) < .000000001m, "Wrong right margin");
Assert(sheet.Tiles[8].Y + settings.Height + settings.VerticalMargin == 210m, "Wrong bottom margin");
Assert(sheet.Marks.All(line => new[] { line.X1, line.X2 }.All(x => x > 0 && x < 297) &&
    new[] { line.Y1, line.Y2 }.All(y => y > 0 && y < 210)), "Cut mark outside page");
Assert(PassportPrintPdf.Calculate(settings with { Rows = 1, CutMarks = false }).Marks.Length == 0, "Cut marks cannot be disabled");
Reject(settings with { Rows = 4 });
Reject(settings with { HorizontalMargin = 2 });
Reject(settings with { HorizontalMargin = 85 });
Reject(settings with { Width = 55, Height = 40 });
using var output = File.Create(args.Single());
PassportPrintPdf.Write(output, sheet, 2, 2, new byte[] { 255,0,0, 0,255,0, 0,0,255, 255,255,255 });
Console.WriteLine("Passport exact-size layout and PDF generation passed.");
