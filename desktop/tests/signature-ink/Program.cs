using System.Drawing;
using CamLabDesktop;

static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
var ink = new SignatureInk();
Check(!ink.Add(new[] { new PointF(float.NaN, 0) }), "Invalid point accepted");
Check(ink.Add(new[] { new PointF(.08f, .72f), new PointF(.48f, .22f), new PointF(.80f, .65f) }), "First stroke");
Check(ink.Add(new[] { new PointF(1, 0) }), "Edge dot");
ink.Undo(); Check(ink.Strokes.Length == 1 && ink.CanRedo, "Undo failed");
ink.Redo(); Check(ink.Strokes.Length == 2 && !ink.CanRedo, "Redo failed");
ink.Clear(); Check(ink.Strokes.Length == 0, "Clear failed");
ink.Undo(); Check(ink.Strokes.Length == 2, "Clear wasn't reversible");
using (var file = File.Create(args[0])) ink.WriteTransparentPng(file);
ink.Undo(); ink.Undo();
Check(ink.Strokes.Length == 0 && ink.CanRedo, "Undo chain failed");
Check(ink.Add(new[] { new PointF(0, 1) }) && !ink.CanRedo, "New branch did not invalidate redo");
using (var file = File.Create(args[1])) ink.WriteTransparentPng(file);
var bounded = new SignatureInk();
Check(!bounded.Add(Enumerable.Range(0, 120).Select(i => new PointF(i % 2, 0)).ToArray()), "Path length cap missing");
for (int i = 0; i < SignatureInk.MaxStrokes; i++) Check(bounded.Add(new[] { new PointF(.5f, .5f) }), "Dot was rejected");
Check(!bounded.Add(new[] { new PointF(.5f, .5f) }), "Stroke count cap missing");
Console.WriteLine("Signature history, edit bounds, edge dot and transparent PNG generation passed.");
