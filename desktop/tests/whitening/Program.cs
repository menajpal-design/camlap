using System.IO.Compression;
using CamLabDesktop;
#if WINDOWS
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
#endif

static partial class WhiteningSmoke
{
    private const int Width = 1100;
    private const int Height = 850;
    private const int TextX = 80;
    private const int TextY = 72;
    private static readonly byte[] BilingualMask = LoadBilingualMask();

    public static void Main()
    {
        TestOriginalImageHeaders();
        foreach (bool hardShadow in new[] { false, true })
        {
            int[] source = MakeFixture(hardShadow);
            int[] previous = (int[])source.Clone();
            int[] white = ApplyCore(source, soft: false);
            int[] soft = ApplyCore(source, soft: true);
            CheckPage(white, soft: false, hardShadow);
            CheckPage(soft, soft: true, hardShadow);
            Require(source.SequenceEqual(previous), "Source pixels changed");
            int[] darker = ApplyCore(source, soft: false, brightness: -25);
            int[] brighter = ApplyCore(source, soft: false, brightness: 25);
            int[] flatter = ApplyCore(source, soft: false, contrast: -35);
            const int pencil = 415 * Width + 220;
            Require(White(darker[pencil]) < White(white[pencil]) && White(brighter[pencil]) > White(white[pencil]),
                "Manual brightness no longer adjusts the corrected page");
            Require(White(flatter[25 * Width + 95]) < White(white[25 * Width + 95]),
                "Manual contrast no longer adjusts the corrected page");
        }

        int[] tiny = [unchecked((int)0xb8999999)];
        DocumentWhitening.Estimate(tiny, 1, 1).ApplyRow(tiny, 0, 1, soft: false);
        Require((uint)tiny[0] >> 24 == 184 && White(tiny[0]) == 255, "Single pixel alpha changed or did not whiten");
        int[] transparent = [0, unchecked((int)0xffa6a6a6)];
        DocumentWhitening.Estimate(transparent, 2, 1).ApplyRow(transparent, 0, 1, soft: false);
        Require(transparent[0] == 0 && White(transparent[1]) == 255, "Transparent padding tinted the sample");
        var landscape = DocumentWhitening.GetSampleSize(Width, Height);
        var portrait = DocumentWhitening.GetSampleSize(Height, Width);
        Require(landscape.Width == 680 && portrait.Height == 680 && landscape.Height == portrait.Width,
            "Preview scale is not bounded equally for both orientations");
        Console.WriteLine("PASS: both Windows paper profiles whiten gradient/hard-shadow fixtures while preserving Bengali/English text, pencil, stamps, alpha and manual controls.");
#if WINDOWS
        TestNativeEntry();
        TestOriginalResolutionExport();
#else
        Console.WriteLine("SKIP: native GDI+ and original-size export round-trip require Windows; header and math verified on this host.");
#endif
    }

    private static int[] MakeFixture(bool hardShadow)
    {
        var src = new int[Width * Height];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                double u = x / (double)Width, v = y / (double)Height;
                int light = hardShadow ? (x < Width * 2 / 5 ? 111 : 213) + (int)(19 * v)
                    : 119 + (int)(103 * u + 10 * v);
                int noise = (x * 7919 + y * 479) % 9 - 4, b = light + noise;
                src[y * Width + x] = Pixel(b + 8, b, b - 9);
            }

        for (int y = 0; y < TextMask.Height; y++)
            for (int x = 0; x < TextMask.Width; x++)
                if (HasLetter(x, y)) src[(y + TextY) * Width + x + TextX] = Pixel(33, 29, 28);

        for (int y = 350; y < 680; y++)
            if (y % 83 < 3)
                for (int x = 80; x < 1020; x++)
                {
                    int p = src[y * Width + x];
                    src[y * Width + x] = Pixel(Red(p) * 80 / 100, Green(p) * 80 / 100, Blue(p) * 80 / 100);
                }

        for (int y = 673; y < 715; y++)
            for (int x = 0; x < 34; x++)
            {
                src[y * Width + 121 + x] = Pixel(166, 32, 41);
                src[y * Width + 801 + x] = Pixel(22, 72, 165);
            }
        return src;
    }

    private static int[] ApplyCore(int[] source, bool soft, int brightness = 0, int contrast = 0)
    {
        var size = DocumentWhitening.GetSampleSize(Width, Height);
        var sample = new int[size.Width * size.Height];
        // Recreate Android's bilinear illumination preview without any GDI dependency.
        for (int y = 0; y < size.Height; y++)
        {
            double sy = (y + 0.5d) * Height / size.Height - 0.5d;
            int y0 = (int)sy, wy = (int)((sy - y0) * 256d);
            for (int x = 0; x < size.Width; x++)
            {
                double sx = (x + 0.5d) * Width / size.Width - 0.5d;
                int x0 = (int)sx, wx = (int)((sx - x0) * 256d);
                int a = source[y0 * Width + x0], b = source[y0 * Width + x0 + 1];
                int c = source[(y0 + 1) * Width + x0], d = source[(y0 + 1) * Width + x0 + 1];
                sample[y * size.Width + x] = Pixel(
                    Mix(Red(a), Red(b), Red(c), Red(d), wx, wy),
                    Mix(Green(a), Green(b), Green(c), Green(d), wx, wy),
                    Mix(Blue(a), Blue(b), Blue(c), Blue(d), wx, wy));
            }
        }
        var model = DocumentWhitening.Estimate(sample, size.Width, size.Height);
        var output = (int[])source.Clone();
        for (int row = 0; row < Height; row++)
            model.ApplyRow(output.AsSpan(row * Width, Width), row, Height, soft, brightness, contrast);
        return output;
    }

    private static void CheckPage(int[] output, bool soft, bool hardShadow)
    {
        foreach (int x in new[] { 10, 95, 220, 365, 505, 711, 985, 1090 })
        {
            foreach (int y in new[] { 25, 335, 730, 829 })
                Require(White(output[y * Width + x]) >= (soft ? 235 : 245), $"Gray paper at {x},{y}: {White(output[y * Width + x])}");
            if (80 <= x && x <= 1019)
                Require(Math.Max(Red(output[415 * Width + x]), Blue(output[415 * Width + x])) <= (soft ? 225 : 219),
                    $"Faint pencil was erased at x={x}");
        }

        if (hardShadow)
            Require(White(output[335 * Width + 438]) >= (soft ? 235 : 245), "Gray fringe on dark side of hard shadow");
        int red = output[690 * Width + 136], blue = output[690 * Width + 815];
        Require(Red(red) - Green(red) >= 85 && Blue(blue) - Red(blue) >= 85, "Colored stamp hue washed out");

        int firstLine = 0, secondLine = 0;
        for (int y = 0; y < TextMask.Height; y++)
            for (int x = 0; x < TextMask.Width; x++)
                if (HasLetter(x, y))
                {
                    int p = output[(y + TextY) * Width + x + TextX];
                    Require(Math.Max(Red(p), Math.Max(Green(p), Blue(p))) <= 112, $"Dark lettering washed out at {x},{y}");
                    if (y < 110) firstLine++;
                    else secondLine++;
                }
        Require(firstLine > 2000 && secondLine > 2000, "Bilingual text fixture did not load");
    }

#if WINDOWS
    private static void TestNativeEntry()
    {
        foreach (bool hardShadow in new[] { false, true })
        {
            int[] source = MakeFixture(hardShadow);
            using var bitmap = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
            bitmap.SetResolution(300, 300);
            WritePixels(bitmap, source);
            using var white = NativeEngine.ApplyDocFilterWithAdjust(bitmap, 2, 0, 0);
            using var soft = NativeEngine.ApplyDocFilter(bitmap, 6);
            using var original = NativeEngine.ApplyDocFilterWithAdjust(bitmap, 0, 0, 0);
            using var manuallyDarkened = NativeEngine.ApplyDocFilterWithAdjust(bitmap, 2, -25, 0);
            Require(white.Width == Width && white.Height == Height && Math.Abs(white.HorizontalResolution - 300f) < 0.01f,
                "Native filter changed render dimensions or usable DPI");
            Require(ReadPixels(original).SequenceEqual(source) && ReadPixels(bitmap).SequenceEqual(source),
                "Original mode or source pixels changed");
            CheckPage(ReadPixels(white), soft: false, hardShadow);
            CheckPage(ReadPixels(soft), soft: true, hardShadow);
            Require(manuallyDarkened.GetPixel(220, 415).R < white.GetPixel(220, 415).R,
                "Native entry forgot its brightness slider");

            using var png = new MemoryStream();
            white.Save(png, ImageFormat.Png);
            png.Position = 0;
            using var decoded = new Bitmap(png);
            CheckPage(ReadPixels(decoded), soft: false, hardShadow);
        }

        using var tiny = new Bitmap(1, 1, PixelFormat.Format32bppArgb);
        tiny.SetPixel(0, 0, Color.FromArgb(184, 153, 153, 153));
        using var whiteTiny = NativeEngine.ApplyDocFilter(tiny, 2);
        Require(whiteTiny.GetPixel(0, 0).A == 184 && whiteTiny.GetPixel(0, 0).R >= 250, "Native 1px alpha regression");
        Console.WriteLine("PASS: actual NativeEngine Magic Color/Soft White GDI+ paths and PNG save/reopen, source bytes and dimensions unchanged.");
    }

    private static int[] ReadPixels(Bitmap bmp)
    {
        var pixels = new int[bmp.Width * bmp.Height];
        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int row = 0; row < bmp.Height; row++)
                Marshal.Copy(IntPtr.Add(data.Scan0, row * data.Stride), pixels, row * bmp.Width, bmp.Width);
            return pixels;
        }
        finally { bmp.UnlockBits(data); }
    }

    private static void WritePixels(Bitmap bmp, int[] pixels)
    {
        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int row = 0; row < bmp.Height; row++)
                Marshal.Copy(pixels, row * bmp.Width, IntPtr.Add(data.Scan0, row * data.Stride), bmp.Width);
        }
        finally { bmp.UnlockBits(data); }
    }

#endif

    private static byte[] LoadBilingualMask()
    {
        using var compressed = new MemoryStream(Convert.FromBase64String(TextMask.Zlib));
        using var stream = new ZLibStream(compressed, CompressionMode.Decompress);
        byte[] pixels = new byte[((TextMask.Width + 7) / 8) * TextMask.Height];
        stream.ReadExactly(pixels);
        return pixels;
    }

    private static bool HasLetter(int x, int y) =>
        (BilingualMask[y * ((TextMask.Width + 7) / 8) + x / 8] & (128 >> (x % 8))) != 0;
    private static int Pixel(int r, int g, int b) => unchecked((int)0xff000000) | r << 16 | g << 8 | b;
    private static int Red(int p) => (p >> 16) & 255;
    private static int Green(int p) => (p >> 8) & 255;
    private static int Blue(int p) => p & 255;
    private static int White(int p) => Math.Min(Red(p), Math.Min(Green(p), Blue(p)));
    private static int Mix(int a, int b, int c, int d, int x, int y)
    {
        int ab = ((256 - x) * a + x * b + 128) >> 8;
        int cd = ((256 - x) * c + x * d + 128) >> 8;
        return ((256 - y) * ab + y * cd + 128) >> 8;
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
