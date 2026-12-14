using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace CamLabDesktop;

internal static class ManualPaperShadowBitmap
{
    internal static Bitmap? CreateCopy(Bitmap image, ManualPaperShadow.Region area, out int changed)
    {
        if (!ManualPaperShadow.ValidSize(area.Width, area.Height) || area.X < 0 || area.Y < 0 ||
            (long)area.X + area.Width > image.Width || (long)area.Y + area.Height > image.Height ||
            (long)image.Width * image.Height > ManualPaperShadow.MaxImagePixels)
            throw new ArgumentException("Use a page up to 12 MP and select 16 × 16 pixels through 2 MP inside it.");
        // A writable bitmap often shares image metadata with Clone, but never shares writable pixel memory.
        var copy = image.Clone(new Rectangle(0, 0, image.Width, image.Height), PixelFormat.Format32bppArgb);
        bool transferred = false;
        try
        {
            var rect = new Rectangle(area.X, area.Y, area.Width, area.Height);
            var bits = copy.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                int rowBytes = checked(area.Width * 4);
                var original = new byte[checked(rowBytes * area.Height)];
                for (int y = 0; y < area.Height; y++)
                    Marshal.Copy(IntPtr.Add(bits.Scan0, y * bits.Stride), original, y * rowBytes, rowBytes);
                var restored = ManualPaperShadow.Lift(original, area.Width, area.Height, out changed);
                if (restored == null) return null;
                for (int y = 0; y < area.Height; y++)
                    Marshal.Copy(restored, y * rowBytes, IntPtr.Add(bits.Scan0, y * bits.Stride), rowBytes);
            }
            finally { copy.UnlockBits(bits); }
            transferred = true;
            return copy;
        }
        finally { if (!transferred) copy.Dispose(); }
    }

    internal static void SavePngNewCopy(Bitmap image, string destination)
    {
        string path = Path.GetFullPath(destination);
        if (!string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Use a .png filename.");
        string tmp = Path.Combine(Path.GetDirectoryName(path)!, ".camlab-shadow-" + Guid.NewGuid().ToString("N") + ".tmp");
        bool ownsTemp = false;
        try
        {
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ownsTemp = true;
                image.Save(stream, ImageFormat.Png);
                stream.Flush(flushToDisk: true);
            }
            File.Move(tmp, path, overwrite: false);
        }
        finally
        {
            if (ownsTemp)
            {
                try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }
}
