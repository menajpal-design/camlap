using System.Diagnostics;
using CamLabDesktop;

static void VerifyModelPolicy()
{
    var raster = new byte[] { 255, 255, 255 };
    string path = Path.Combine(Path.GetTempPath(), "camlab-model-policy-" + Guid.NewGuid().ToString("N") + ".onnx");
    try
    {
        File.WriteAllBytes(path, new byte[] { 0 });
        try { CocoObjectDetector.Detect(path, raster, 1, 1, 17); throw new Exception("Wrong-length model accepted."); }
        catch (InvalidDataException) { }
        using (var file = new FileStream(path, FileMode.Truncate)) file.SetLength(CocoObjectDetector.ModelLength);
        try { CocoObjectDetector.Detect(path, raster, 1, 1, 17); throw new Exception("Wrong same-size model accepted."); }
        catch (InvalidDataException) { }
        try { CocoObjectDetector.Detect(path, raster, 1, 1, int.MaxValue); throw new Exception("Unsupported category accepted."); }
        catch (ArgumentException) { }
    }
    finally { File.Delete(path); }
}
VerifyModelPolicy();
if (args.Length == 1 && args[0] == "--policy-only")
{
    Console.WriteLine("Model policy: wrong length, wrong digest and unsupported class rejected (no real inference).");
    return;
}
if (args.Length != 2) throw new ArgumentException("Supply model.onnx and cats.rgb, or --policy-only.");

const int w = 640, h = 480;
byte[] rgb = File.ReadAllBytes(args[1]);
CocoObjectDetector.Hit[] Run(byte[] input, float score)
{
    var timer = Stopwatch.StartNew();
    var found = CocoObjectDetector.Detect(args[0], input, w, h, 17, score,
        ms => Console.WriteLine($"ONNX Runtime Run: {ms} ms"));
    Console.WriteLine($"Model read, verify, load and inference: {timer.ElapsedMilliseconds} ms ({score:P0})");
    return found;
}
var baseline = Run(rgb, .50f);
if (baseline.Length != 1 || baseline[0].Score <= .9f) throw new Exception("Unexpected default-threshold baseline.");
var hits = Run(rgb, .30f);
foreach (var hit in hits) Console.WriteLine(hit);
if (hits.Length != 2 || hits.Count(h => (h.X1 + h.X2) / 2 < .52) != 1)
    throw new Exception("Expected the two distinct cats on opposite sides of COCO 39769.");
var blank = new byte[w * h * 3];
Array.Fill(blank, (byte)255);
if (Run(blank, .30f).Length != 0) throw new Exception("Blank image hallucinated cats.");
try { CocoObjectDetector.Detect(args[1], rgb, w, h, 17); throw new Exception("Wrong model accepted."); }
catch (InvalidDataException) { }
Console.WriteLine("CPU ONNX inference: one high-confidence cat at 50%, two independently localized cats at 30%, no cats on blank image, incorrect model refused.");

Console.WriteLine($"Process peak working set (includes runtime and model load): {Process.GetCurrentProcess().PeakWorkingSet64 / (1024 * 1024)} MiB");
