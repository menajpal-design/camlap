#if PDF_PREVIEW_SMOKE
using System.Drawing.Imaging;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CamLabDesktop;

/// <summary>Only compiled into the disposable single-file QA build, never included in the released executable.</summary>
internal static class PdfPreviewPackagedSmoke
{
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args.Length != 4 || Path.GetExtension(args[2]) != ".png" || Path.GetExtension(args[3]) != ".json")
            return 2;
        // WinExe need not have a usable console. Persist a standalone QA-only sidecar instead.
        using var report = new FileStream(args[3], FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        string stage = "preflight";
        string? exceptionType = null;
        int? failureHResult = null;
        int exit = 1;
        PdfPagePreviewBitmap.Geometry? expected = null;
        var renderer = new PdfPagePreviewBitmap.Diagnostic();
        try
        {
            var snapshot = PdfHighlightSnapshot.Capture(args[1], PdfStickyNote.MaxBytes);
            using var input = snapshot.OpenRead();
            using var document = PdfStickyNote.OpenForCopy(input);
            if (!PdfStickyNote.IsSelfContainedForPreview(document))
                throw new NotSupportedException();
            expected = new(PdfStickyNote.GetHighlightPageGeometry(document, 1),
                PdfStickyNote.GetHighlightMediaGeometry(document, 1));
            stage = "native-preview";
            var raster = await PdfPagePreviewBitmap.TryRenderAsync(snapshot, 1, expected.Value, renderer);
            using var image = raster.Image;
            if (image == null)
            {
                exit = 3;
                return exit;
            }
            stage = "save-png";
            using (var output = new FileStream(args[2], FileMode.CreateNew, FileAccess.Write, FileShare.None))
                image.Save(output, ImageFormat.Png);
            stage = "complete";
            exit = 0;
            return exit;
        }
        catch (Exception error)
        {
            exceptionType = error.GetType().Name;
            failureHResult = error.HResult;
            return exit;
        }
        finally
        {
            // Fixed stage labels, runtime versions and numerical geometry only. No paths, contents or exception text.
            JsonSerializer.Serialize(report, new
            {
                stage, exit, exceptionType, failureHResult,
                os = Environment.OSVersion.Version.ToString(),
                runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
                architecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
                expected, renderer
            }, new JsonSerializerOptions { WriteIndented = true, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals });
        }
    }
}
#endif
