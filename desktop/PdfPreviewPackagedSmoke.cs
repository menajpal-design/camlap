#if PDF_PREVIEW_SMOKE
using System.Drawing.Imaging;

namespace CamLabDesktop;

/// <summary>Only compiled into the disposable single-file QA build, never included in the released executable.</summary>
internal static class PdfPreviewPackagedSmoke
{
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args.Length != 3 || Path.GetExtension(args[2]) != ".png") return 2;
        try
        {
            var snapshot = PdfHighlightSnapshot.Capture(args[1], PdfStickyNote.MaxBytes);
            using var input = snapshot.OpenRead();
            using var document = PdfStickyNote.OpenForCopy(input);
            if (!PdfStickyNote.IsSelfContainedForPreview(document)) return 1;
            var page = new PdfPagePreviewBitmap.Geometry(PdfStickyNote.GetHighlightPageGeometry(document, 1),
                PdfStickyNote.GetHighlightMediaGeometry(document, 1));
            var raster = await PdfPagePreviewBitmap.TryRenderAsync(snapshot, 1, page);
            using var image = raster.Image;
            if (image == null) return 3;
            using var output = new FileStream(args[2], FileMode.CreateNew, FileAccess.Write, FileShare.None);
            image.Save(output, ImageFormat.Png);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
#endif
