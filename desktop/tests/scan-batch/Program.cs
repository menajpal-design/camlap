using CamLabDesktop;
#if NATIVE_SCAN_BATCH
using System.Drawing.Imaging;
using System.Security.Cryptography;
#endif

static void Check(bool pass, string message) { if (!pass) throw new Exception(message); }
byte[] webp = Convert.FromBase64String("UklGRh4AAABXRUJQVlA4TBEAAAAvEcACAAdQ0HoUqv+BiOh/AAA=");
Check(ScanBatchInputHeader.Read(new MemoryStream(webp)) == new ScanBatchInputHeader(ScanInputFormat.WebP,18,12), "Valid still WebP header refused");
static void Refuse(byte[] bytes)
{
    try { ScanBatchInputHeader.Read(new MemoryStream(bytes)); throw new Exception("Invalid image header accepted"); }
    catch (Exception ex) when (ex is IOException or InvalidDataException) { }
}
var badRiff = (byte[])webp.Clone(); badRiff[4] ^= 1; Refuse(badRiff);
var bigWebP = (byte[])webp.Clone();
System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bigWebP.AsSpan(21,4), 0x0fffffff);
Refuse(bigWebP);
var animated = (byte[])webp.Clone(); "ANIM"u8.CopyTo(animated.AsSpan(12, 4)); Refuse(animated);
byte[] bmp = new byte[70];
"BM"u8.CopyTo(bmp); bmp[2] = 70; bmp[10] = 54; bmp[14] = 40; bmp[18] = 2; bmp[22] = 2; bmp[26] = 1; bmp[28] = 24;
Check(ScanBatchInputHeader.Read(new MemoryStream(bmp)) == new ScanBatchInputHeader(ScanInputFormat.Bmp,2,2), "Valid BMP header refused");
bmp[20] = 1; Refuse(bmp);
var processed = new List<string>();
var pages = new List<Tracked>();
var seenProgress = new List<int>();
using (var batch = await Task.Run(() => ScanBatchQueue.Run(
    new[] { "z-first.png", "Z-first.png", "invalid.png", "a-second.jpg", "oversize.png", "m-third.jpg" },
    path =>
    {
        string name = Path.GetFileName(path);
        processed.Add(name);
        if (name == "invalid.png") throw new InvalidDataException("synthetic corrupt photo");
        var p = new Tracked(name); pages.Add(p); return p;
    }, p => p.Name == "oversize.png" ? ScanBatchQueue.Budget + 1 : 12L, new InlineProgress(seenProgress), CancellationToken.None)))
{
    Check(seenProgress.SequenceEqual(Enumerable.Range(1, 6)), "Progress changed order or missed a selection");
    Check(batch.Pages.Select(x => x.Name).SequenceEqual(new[] { "z-first.png", "a-second.jpg", "m-third.jpg" }), "Result reordered");
    Check(processed.SequenceEqual(new[] { "z-first.png", "invalid.png", "a-second.jpg", "oversize.png", "m-third.jpg" }), "Duplicate was processed");
    Check(batch.Duplicates == 1 && batch.Failures.Select(x => x.Position).SequenceEqual(new[] { 3, 5 }), "Partial failure positions lost");
    Check(pages.Single(p => p.Name == "oversize.png").Disposed, "Budget failure leaked page");
}
Check(pages.All(x => x.Disposed), "Unaccepted staged pages leaked");
using var cancel = new CancellationTokenSource();
var cancelledPages = new List<Tracked>();
try
{
    using var batch = ScanBatchQueue.Run(new[] { "first.jpg", "second.jpg", "never.jpg" }, path =>
    {
        var t = new Tracked(path); cancelledPages.Add(t);
        if (cancelledPages.Count == 2) cancel.Cancel();
        return t;
    }, _ => 4, null, cancel.Token);
    throw new Exception("Cancelled batch returned pages");
}
catch (OperationCanceledException) { }
Check(cancelledPages.Count == 2 && cancelledPages.All(p => p.Disposed), "Cancellation did not dispose every staged page or processed later selection");
Console.WriteLine("Sequential order, duplicate paths, partial failure positions, memory bound, progress and Cancel disposal passed.");

#if NATIVE_SCAN_BATCH
string folder = args.Single();
Directory.CreateDirectory(folder);
string z = Path.Combine(folder, "z-first.png"), a = Path.Combine(folder, "a-second.jpg"), bad = Path.Combine(folder, "bad.png");
using (var red = new Bitmap(180, 100))
{
    using (var g = Graphics.FromImage(red)) g.Clear(Color.Red);
    red.Save(z, ImageFormat.Png);
}
using (var blue = new Bitmap(110, 205))
{
    using (var g = Graphics.FromImage(blue)) g.Clear(Color.Blue);
    blue.Save(a, ImageFormat.Jpeg);
}
string bmpPath = Path.Combine(folder, "m-third.bmp"), webpPath = Path.Combine(folder, "w-still.webp");
using (var green = new Bitmap(90, 81))
{
    using (var g = Graphics.FromImage(green)) g.Clear(Color.Lime);
    green.Save(bmpPath, ImageFormat.Bmp);
}
File.WriteAllBytes(webpPath, webp);
File.WriteAllText(bad, "not an image");
static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
string[] input = { z, bad, a, bmpPath, webpPath };
string[] before = input.Select(Hash).ToArray();
using var native = await Task.Run(() => ScanBatchQueue.Run(new[] { z, z, bad, a, bmpPath },
    path => ScanBatchBitmap.Process(path, 0, false), p => p.RetainedBytes, null, CancellationToken.None));
Check(native.Pages.Count == 3 && native.Duplicates == 1 && native.Failures.Single().Position == 3, "Native batch report mismatch");
var p0 = native.Pages[0]; var p1 = native.Pages[1];
Check(p0.Raw.Size == new Size(180,100) && p1.Raw.Size == new Size(110,205), "Reordered or unexpectedly resized source");
Check(p0.Filtered.GetPixel(90,50).R >= 245 && p1.Filtered.GetPixel(55,100).B >= 245, "Unexpected native page color");
Check(native.Pages[2].Raw.Size == new Size(90,81) && native.Pages[2].Filtered.GetPixel(40,40).G >= 245, "Native BMP was not accepted in original order");
bool baselineWebP;
try
{
    using var beforeBatch = NativeEngine.LoadBitmapOriented(webpPath, 1800);
    baselineWebP = beforeBatch.Width == 18 && beforeBatch.Height == 12;
}
catch (Exception ex) when (ex is ArgumentException or OutOfMemoryException or System.Runtime.InteropServices.ExternalException)
{ baselineWebP = false; }
using var web = ScanBatchQueue.Run(new[] { webpPath }, path => ScanBatchBitmap.Process(path, 0, false),
    p => p.RetainedBytes, null, CancellationToken.None);
Check((web.Pages.Count == 1) == baselineWebP, "Bounded path regressed WebP capability relative to the prior real GDI decoder");
if (!baselineWebP) Check(web.Failures.Single().Reason.Contains("WebP"), "Unsupported WebP was not reported explicitly");
Console.WriteLine($"Windows GDI baseline still WebP fixture: {(baselineWebP ? "supported on this runner; bounded path matched" : "unsupported on this runner; bounded path reported format error")}");
Check(input.Select(Hash).SequenceEqual(before), "Native batch touched an input");
Console.WriteLine("Actual GDI PNG/JPEG/BMP ordered scan and readonly sources passed.");
#endif

sealed class InlineProgress(List<int> items) : IProgress<int>
{ public void Report(int n) => items.Add(n); }
sealed class Tracked(string name) : IDisposable
{
    internal string Name { get; } = name;
    internal bool Disposed { get; private set; }
    public void Dispose() { if (Disposed) throw new Exception("Double disposal"); Disposed = true; }
}
