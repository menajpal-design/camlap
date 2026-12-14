using CamLabDesktop;

static void Assert(bool value) { if (!value) throw new Exception("ID-1 geometry mismatch."); }
static PassportPrintPdf.Raster Sample(int channel)
{
    byte[] pixels = new byte[159 * 100 * 3];
    for (int i = channel; i < pixels.Length; i += 3) pixels[i] = 255;
    return new(159, 100, pixels);
}
foreach (bool horizontal in new[] { false, true })
{
    var tiles = IdCardPrintPdf.Layout(horizontal, 8, 6);
    Assert(tiles[1].X - tiles[0].X == (horizontal ? IdCardPrintPdf.Width + 6 : 0));
    Assert(tiles[1].Y - tiles[0].Y == (horizontal ? 0 : IdCardPrintPdf.Height + 6));
    using var output = File.Create(args[horizontal ? 1 : 0]);
    IdCardPrintPdf.Write(output, horizontal, 8, 6, Sample(0), Sample(2));
}
static void Reject(Action action)
{
    try { action(); }
    catch (ArgumentException) { return; }
    throw new Exception("Invalid layout or source aspect was accepted.");
}
Reject(() => IdCardPrintPdf.Layout(true, 18, 6));
Reject(() => IdCardPrintPdf.Layout(false, 60, 90));
Reject(() => IdCardPrintPdf.ValidateAspect(100, 159));
Reject(() => IdCardPrintPdf.ValidateAspect(170, 100));
Console.WriteLine("ID-1 geometry, clipping rejection and PDF generation passed.");
