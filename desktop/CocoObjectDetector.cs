using System.Security.Cryptography;
using System.Diagnostics;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace CamLabDesktop;

internal static class CocoObjectDetector
{
    internal const string ModelFile = "ssd_mobilenet_v1_12.onnx";
    internal const int ModelLength = 29_461_455, MaxSide = 640;
    internal const string ModelSha256 = "b8fba5e404077d4048d27fcd1667e85e27e192eb9bf51e696c46a3acd7d21058";
    internal const float DefaultScore = .50f;
    private static readonly SemaphoreSlim InferenceGate = new(1, 1);

    // Deliberate supported subset of the checkpoint's sparse COCO category IDs.
    internal sealed record Category(int Id, string Label) { public override string ToString() => Label; }
    internal static readonly Category[] Categories =
    {
        new(17, "Cat"), new(18, "Dog"), new(1, "Person"), new(2, "Bicycle"), new(3, "Car"),
        new(44, "Bottle"), new(47, "Cup"), new(62, "Chair"), new(75, "Remote control")
    };
    internal readonly record struct Hit(float X1, float Y1, float X2, float Y2, float Score);

    internal static Hit[] Detect(string modelPath, byte[] rgb, int width, int height, int category, float minScore = DefaultScore, Action<long>? onInferenceMilliseconds = null)
    {
        if (!InferenceGate.Wait(0)) throw new InvalidOperationException("Another object detection is still running.");
        try { return DetectCore(modelPath, rgb, width, height, category, minScore, onInferenceMilliseconds); }
        finally { InferenceGate.Release(); }
    }

    private static Hit[] DetectCore(string modelPath, byte[] rgb, int width, int height, int category, float minScore, Action<long>? onInferenceMilliseconds)
    {
        if (!Categories.Any(c => c.Id == category) || width is < 1 or > MaxSide || height is < 1 or > MaxSide ||
            rgb.Length != width * height * 3 || !float.IsFinite(minScore) || minScore is < .30f or > .90f)
            throw new ArgumentException("Unsupported image dimensions or object category.");

        using var file = new FileStream(modelPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length != ModelLength) throw new InvalidDataException("The ONNX model does not match the supported checkpoint.");
        byte[] model = new byte[ModelLength];
        file.ReadExactly(model);
        if (!Convert.ToHexString(SHA256.HashData(model)).Equals(ModelSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The model SHA-256 does not match the supported checkpoint.");
        using var options = new SessionOptions { IntraOpNumThreads = 2, InterOpNumThreads = 1 };
        using var session = new InferenceSession(model, options);
        var tensor = new DenseTensor<byte>(rgb, new[] { 1, height, width, 3 });
        var timer = Stopwatch.StartNew();
        using var results = session.Run(new[] { NamedOnnxValue.CreateFromTensor("inputs", tensor) });
        onInferenceMilliseconds?.Invoke(timer.ElapsedMilliseconds);
        var outputs = results.ToDictionary(x => x.Name, x => x.AsTensor<float>());
        var boxes = outputs["detection_boxes"];
        var scores = outputs["detection_scores"];
        var classes = outputs["detection_classes"];
        var count = outputs["num_detections"];
        if (boxes.Rank != 3 || boxes.Dimensions[0] != 1 || boxes.Dimensions[2] != 4 ||
            count.Length != 1 || !float.IsFinite(count[0]) || count[0] < 0 || count[0] > 100 ||
            boxes.Dimensions[1] < count[0] || scores.Length < count[0] || classes.Length < count[0])
            throw new InvalidDataException("Unexpected detector output shape.");
        var hits = new List<Hit>();
        // The published graph already applies NMS. Do not impose a second suppressor on nearby objects.
        for (int i = 0; i < (int)count[0]; i++)
        {
            float score = scores[0, i];
            if (classes[0, i] != category || score < minScore || score > 1 || !float.IsFinite(score)) continue;
            float y1 = boxes[0, i, 0], x1 = boxes[0, i, 1], y2 = boxes[0, i, 2], x2 = boxes[0, i, 3];
            if (!float.IsFinite(x1) || !float.IsFinite(x2) || !float.IsFinite(y1) || !float.IsFinite(y2)) continue;
            x1 = Math.Clamp(x1, 0, 1); x2 = Math.Clamp(x2, 0, 1);
            y1 = Math.Clamp(y1, 0, 1); y2 = Math.Clamp(y2, 0, 1);
            if (x2 > x1 && y2 > y1) hits.Add(new(x1, y1, x2, y2, score));
        }
        return hits.ToArray();
    }
}
