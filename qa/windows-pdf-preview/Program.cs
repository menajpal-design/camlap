using System.Runtime.InteropServices;
using System.Text.Json;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

return await RunAsync(args);

static async Task<int> RunAsync(string[] args)
{
    const int maxSource = 4 * 1024 * 1024, maxPng = 8 * 1024 * 1024, maxEdge = 960, maxPages = 10;
    if (args.Length != 2)
    {
        Console.Error.WriteLine("Usage: NativePdfPreviewSmoke <source.pdf> <new-output.png>");
        return 2;
    }
    if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
    {
        Console.Error.WriteLine("Unsupported host. The native smoke requires Windows 10 1809 or later.");
        return 3;
    }

    try
    {
        var source = Path.GetFullPath(args[0]);
        var target = Path.GetFullPath(args[1]);
        if (!string.Equals(Path.GetExtension(source), ".pdf", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetExtension(target), ".png", StringComparison.OrdinalIgnoreCase) || File.Exists(target))
        {
            Console.Error.WriteLine("Use a local .pdf fixture and a distinct, non-existing .png target.");
            return 2;
        }
        // Smoke fixture only. No shell launches, URL streams or password prompts.
        EnsureLocalDrive(source);
        EnsureLocalDrive(target);
        using var file = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (!file.CanSeek || file.Length is < 8 or > maxSource)
            throw new InvalidDataException("Missing or oversize local fixture (limit 4 MiB).");
        using var projected = file.AsRandomAccessStream();
        var pdf = await PdfDocument.LoadFromStreamAsync(projected);
        if (pdf.IsPasswordProtected || pdf.PageCount is < 1 or > maxPages)
            throw new InvalidDataException("Protected or oversize page count (limit ten pages).");
        using var page = pdf.GetPage(0);
        if (page.Rotation != PdfPageRotation.Normal)
            throw new InvalidDataException("This geometry smoke tests unrotated pages only.");
        double w = page.Size.Width, h = page.Size.Height;
        var crop = page.Dimensions.CropBox;
        var media = page.Dimensions.MediaBox;
        if (!double.IsFinite(w) || !double.IsFinite(h) || w is < 24 or > 4000 || h is < 24 or > 4000 ||
            !double.IsFinite(crop.Width) || !double.IsFinite(crop.Height) || crop.Width <= 0 || crop.Height <= 0)
            throw new InvalidDataException("Page geometry is outside smoke limits.");
        double scale = maxEdge / Math.Max(w, h);
        uint destWidth = (uint)Math.Max(1, Math.Round(w * scale));
        uint destHeight = (uint)Math.Max(1, Math.Round(h * scale));
        if (destWidth > maxEdge || destHeight > maxEdge)
            throw new InvalidDataException("Requested bitmap dimensions are out of bounds.");
        using var output = new InMemoryRandomAccessStream();
        var options = new PdfPageRenderOptions
        {
            DestinationWidth = destWidth,
            DestinationHeight = destHeight,
            BitmapEncoderId = BitmapEncoder.PngEncoderId
            // Do not supply SourceRect: this test is designed to discover the end-to-end native default.
        };
        await page.RenderToStreamAsync(output, options);
        if (output.Size is < 8 or > maxPng)
            throw new InvalidDataException("Native output exceeded the 8 MiB cap.");
        output.Seek(0);
        using var rendered = output.AsStreamForRead();
        byte[] head = new byte[24];
        await rendered.ReadExactlyAsync(head);
        if (!head.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
            !head.AsSpan(12, 4).SequenceEqual("IHDR"u8))
            throw new InvalidDataException("Output is not a PNG.");
        var actualW = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(16, 4));
        var actualH = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(20, 4));
        if (actualW is 0 or > maxEdge || actualH is 0 or > maxEdge)
            throw new InvalidDataException("Native raster exceeded dimension bounds.");
        rendered.Position = 0;
        string temp = Path.Combine(Path.GetDirectoryName(target)!, ".preview-smoke-" + Guid.NewGuid().ToString("N") + ".tmp");
        bool owns = false;
        try
        {
            using (var destination = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                owns = true;
                await rendered.CopyToAsync(destination);
                destination.Flush(flushToDisk: true);
            }
            File.Move(temp, target, overwrite: false);
        }
        finally
        {
            if (owns && File.Exists(temp)) File.Delete(temp);
        }
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            source = Path.GetFileName(source), page = 1, pageCount = pdf.PageCount,
            os = Environment.OSVersion.Version.ToString(), rotation = page.Rotation.ToString(),
            pageSize = new { width = w, height = h },
            crop = new { x = crop.X, y = crop.Y, width = crop.Width, height = crop.Height },
            media = new { x = media.X, y = media.Y, width = media.Width, height = media.Height },
            requestedPixels = new { width = destWidth, height = destHeight },
            pngPixels = new { width = actualW, height = actualH },
            pngBytes = output.Size
        }));
        return 0;
    }
    catch (Exception ex) when (ex is PlatformNotSupportedException or DllNotFoundException or TypeLoadException ||
        (ex is COMException com && unchecked((uint)com.HResult) is 0x80040154 or 0x80004002 or 0x8000000F))
    {
        Console.Error.WriteLine($"OS PDF raster service could not activate (0x{ex.HResult:X8}): {ex.Message}");
        return 3;
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
        or ArgumentException or COMException)
    {
        Console.Error.WriteLine($"Native PDF preview smoke failed (0x{ex.HResult:X8}): {ex.Message}");
        return 1;
    }
}

static void EnsureLocalDrive(string path)
{
    var root = Path.GetPathRoot(path);
    if (root is null || root.StartsWith(@"\") || new DriveInfo(root).DriveType == DriveType.Network)
        throw new ArgumentException("Use an ordinary local Windows drive for both fixture files.");
}
