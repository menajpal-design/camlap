using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Tesseract;

namespace CamLabDesktop;

[SupportedOSPlatform("windows")]
internal static class OfflineTableOcr
{
    private const int SampleEdge = 2000;

    internal static string[][] Recognize(string inputPath, string? testModelDirectory = null)
    {
        using var stream = new FileStream(inputPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        OriginalImageHeader header = OriginalImageHeader.Read(stream);
        stream.Position = 0;
        using var input = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: true);
        Guid format = header.Format == OriginalImageFormat.Jpeg ?
            System.Drawing.Imaging.ImageFormat.Jpeg.Guid : System.Drawing.Imaging.ImageFormat.Png.Guid;
        if (input is not Bitmap bitmap || input.Width != header.Width || input.Height != header.Height || input.RawFormat.Guid != format)
            throw new InvalidDataException("ছবিটির ঘোষিত মাপ বা ফরম্যাট যাচাই করা যায়নি।");
        var orientation = OriginalResolutionImageExport.ReadOrientation(bitmap);
        if (orientation != 1) bitmap.RotateFlip(OriginalResolutionImageExport.OrientationTransform(orientation));

        double ratio = Math.Min(1.0, (double)SampleEdge / Math.Max(bitmap.Width, bitmap.Height));
        int width = Math.Max(1, (int)Math.Round(bitmap.Width * ratio));
        int height = Math.Max(1, (int)Math.Round(bitmap.Height * ratio));
        using var sample = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        using (var graphics = Graphics.FromImage(sample))
        {
            graphics.Clear(Color.White);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(bitmap, new Rectangle(0, 0, width, height), 0, 0, bitmap.Width, bitmap.Height, GraphicsUnit.Pixel);
        }
        byte[] luma = ReadLuma(sample);
        var grid = RuledTableGrid.Detect(luma, width, height);
        if (grid == null)
            throw new InvalidDataException("সম্পূর্ণ সোজা গ্রিড শনাক্ত হয়নি। চারদিকের রেখাসহ একটি ছাপা টেবিল ক্রপ করুন; রেখাহীন, বাঁকা বা জোড়া সেল সমর্থিত নয়।");

        string? tessData = testModelDirectory ?? NativeEngine.EnsureOfflineTessDataDir();
        if (tessData == null || !File.Exists(Path.Combine(tessData, "ben.traineddata")) ||
            !File.Exists(Path.Combine(tessData, "eng.traineddata")))
            throw new InvalidDataException("এই বিল্ডে অফলাইন বাংলা ও ইংরেজি OCR মডেল দুটোই প্রয়োজন।");

        using var engine = new TesseractEngine(tessData, "ben+eng", EngineMode.LstmOnly);
        var cells = new string[grid.RowCount][];
        int recognized = 0;
        for (int row = 0; row < grid.RowCount; row++)
        {
            cells[row] = new string[grid.ColumnCount];
            for (int col = 0; col < grid.ColumnCount; col++)
            {
                var bounds = grid.Cell(row, col);
                if (!grid.HasVisibleInk(luma, width, bounds))
                {
                    cells[row][col] = "";
                    continue;
                }

                // Exclude rules and restore a white border for the OCR engine.
                const int padding = 8;
                using var crop = new Bitmap(bounds.Width + 2 * padding, bounds.Height + 2 * padding, PixelFormat.Format24bppRgb);
                crop.SetResolution(300, 300);
                using (var graphics = Graphics.FromImage(crop))
                {
                    graphics.Clear(Color.White);
                    graphics.DrawImage(sample, new Rectangle(padding, padding, bounds.Width, bounds.Height),
                        bounds.X, bounds.Y, bounds.Width, bounds.Height, GraphicsUnit.Pixel);
                }
                using var png = new MemoryStream();
                crop.Save(png, System.Drawing.Imaging.ImageFormat.Png);
                using var pix = Pix.LoadFromMemory(png.ToArray());
                pix.XRes = pix.YRes = 300;
                using var page = engine.Process(pix, PageSegMode.SingleBlock);
                string text = (page.GetText() ?? string.Empty).Trim();
                if (text.Length == 0 || page.GetMeanConfidence() < 0.30f)
                    throw new InvalidDataException($"সেল {(char)('A' + col)}{row + 1}-এর লেখা নির্ভরযোগ্যভাবে পড়া যায়নি। ভালো আলোয় সোজা ছবি তুলে আবার চেষ্টা করুন।");
                cells[row][col] = text.ReplaceLineEndings("\n");
                recognized++;
            }
        }

        if (recognized == 0)
            throw new InvalidDataException("টেবিলে কোনো লেখা পড়া যায়নি; খালি Excel ফাইল তৈরি হয়নি।");
        return cells;
    }

    private static byte[] ReadLuma(Bitmap sample)
    {
        int width = sample.Width, height = sample.Height;
        var luminance = new byte[checked(width * height)];
        var scanLine = new byte[checked(width * 3)];
        var bits = sample.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            for (int y = 0; y < height; y++)
            {
                Marshal.Copy(IntPtr.Add(bits.Scan0, y * bits.Stride), scanLine, 0, scanLine.Length);
                for (int x = 0; x < width; x++)
                {
                    int at = x * 3;
                    luminance[y * width + x] = (byte)((29 * scanLine[at] + 150 * scanLine[at + 1] + 77 * scanLine[at + 2] + 128) >> 8);
                }
            }
        }
        finally { sample.UnlockBits(bits); }
        return luminance;
    }
}
