using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Tesseract;

namespace CamLabDesktop;

/// <summary>Builds an image PDF with the invisible Bengali and English word layer produced by Tesseract.</summary>
internal static class SearchableScanPdf
{
    private const int Dpi = 300;
    // Original Apache-2.0 glyphless PDF font from Tesseract 5.2.0 (see licenses/Tesseract-PdfFont.txt).
    private const string PdfFont = "AAEAAAAKAIAAAwAgT1MvMlbeyJQAAAEoAAAAYGNtYXAACgA0AAABkAAAAB5nbHlmFSJBJAAAAbgAAAAYaGVhZAt48WUAAACsAAAANmhoZWEMAgQCAAAA5AAAACRobXR4BAAAAAAAAYgAAAAIbG9jYQAMAAAAAAGwAAAABm1heHAABAAFAAABCAAAACBuYW1l8usW2gAAAdAAAABLcG9zdAABAAEAAAIcAAAAIAABAAAAAQAAsJRxEF8PPPUEBwgAAAAAAM+a/G4AAAAA1MOn8gAAAAAEAAgAAAAAEAACAAAAAAAAAAEAAAgA//8AAAQAAAAAAAQAAAEAAAAAAAAAAAAAAAAAAAACAAEAAAACAAQAAQAAAAAAAQAAAAAAAAAAAAAAAAAAAAAAAwAAAZAABQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAUAAQABAAAAAAAAAAAAAAAAAAAAAAAAAAAAR09PRwBAAAAAAAAB//8AAAABAAGAAAAAAAAAAAAAAAAAAAABAAAAAAAABAAAAAAAAAIAAQAAAAAAFAADAAAAAAAUAAYACgAAAAAAAAAAAAAAAAAMAAAAAQAAAAAEAAgAAAMAADEhESEEAPwACAAAAAADACoAAAADAAAABQAWAAAAAQAAAAAABQALABYAAwABBAkABQAWAAAAVgBlAHIAcwBpAG8AbgAgADEALgAwVmVyc2lvbiAxLjAAAAEAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAA=";

    internal static int Save(IReadOnlyList<Bitmap> pages, string outputPath,
        double widthMm, double heightMm, long jpegQuality, CancellationToken cancellationToken = default)
    {
        if (pages.Count == 0) throw new ArgumentException("No pages to export.", nameof(pages));
        string? dataPath = NativeEngine.EnsureOfflineTessDataDir();
        if (dataPath == null || !File.Exists(Path.Combine(dataPath, "ben.traineddata")) ||
            !File.Exists(Path.Combine(dataPath, "eng.traineddata")))
            throw new InvalidOperationException("বাংলা ও ইংরেজির অফলাইন OCR ডেটা নেই। Cam Lab-এর সম্পূর্ণ Windows বিল্ড ব্যবহার করুন।");

        string destination = Path.GetFullPath(outputPath);
        string staged = Path.Combine(Path.GetDirectoryName(destination)!, $".camlab-{Guid.NewGuid():N}.tmp");
        // Use only a generated filename with native Tesseract. The user's selected filename can contain Bengali.
        string work = Path.Combine(Path.GetTempPath(), $"camlab-ocr-pdf-{Guid.NewGuid():N}");
        string outputBase = Path.Combine(work, "scan");
        string input = Path.Combine(work, "page.jpg");
        int pagesWithText = 0;
        try
        {
            Directory.CreateDirectory(work);
            File.WriteAllBytes(Path.Combine(work, "pdf.ttf"), Convert.FromBase64String(PdfFont));
            using (var engine = new TesseractEngine(dataPath, "ben+eng", EngineMode.LstmOnly))
            using (var renderer = ResultRenderer.CreatePdfRenderer(outputBase, work, textonly: false))
            using (renderer.BeginDocument("Cam Lab searchable scan"))
            {
                foreach (Bitmap page in pages)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    // Keep JPEG and its recognized bounding boxes on the same padded page coordinate system.
                    WritePageImage(page, input, widthMm, heightMm, jpegQuality);
                    using var pix = Pix.LoadFromFile(input);
                    pix.XRes = Dpi;
                    pix.YRes = Dpi;
                    using var result = engine.Process(pix, input, PageSegMode.Auto);
                    if (!string.IsNullOrWhiteSpace(result.GetText())) pagesWithText++;
                    if (!renderer.AddPage(result)) throw new IOException("OCR PDF-এ একটি পেজ তৈরি করা যায়নি।");
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            string tempPdf = outputBase + ".pdf";
            if (!new FileInfo(tempPdf).Exists || new FileInfo(tempPdf).Length == 0)
                throw new IOException("OCR PDF তৈরি করা যায়নি।");
            File.Copy(tempPdf, staged);
            File.Move(staged, destination, overwrite: true);
            return pagesWithText;
        }
        finally
        {
            try { File.Delete(staged); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            try { Directory.Delete(work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static void WritePageImage(Bitmap source, string destination, double widthMm, double heightMm, long jpegQuality)
    {
        int width = (int)Math.Round(widthMm * Dpi / 25.4);
        int height = (int)Math.Round(heightMm * Dpi / 25.4);
        using var canvas = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        canvas.SetResolution(Dpi, Dpi);
        double scale = Math.Min((double)width / source.Width, (double)height / source.Height);
        int drawWidth = Math.Clamp((int)Math.Round(source.Width * scale), 1, width);
        int drawHeight = Math.Clamp((int)Math.Round(source.Height * scale), 1, height);
        using (var graphics = Graphics.FromImage(canvas))
        {
            graphics.Clear(Color.White);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(source, new Rectangle((width - drawWidth) / 2, (height - drawHeight) / 2, drawWidth, drawHeight),
                0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
        }
        using var parameters = new EncoderParameters(1);
        parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, Math.Clamp(jpegQuality, 10L, 100L));
        var codec = ImageCodecInfo.GetImageEncoders().First(item => item.FormatID == System.Drawing.Imaging.ImageFormat.Jpeg.Guid);
        // Explicit truncate is required when reusing the same temporary filename for each page.
        using var stream = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None);
        canvas.Save(stream, codec, parameters);
    }
}
