using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace CamLabDesktop;

internal static class ProtectedPassportBackdropBitmap
{
    internal static Bitmap? Create(Bitmap image, IReadOnlyList<Point> outline, out int removed)
    {
        var size = new Rectangle(0, 0, image.Width, image.Height);
        if (size.Width is < 32 or > ProtectedPassportBackdrop.MaxEdge || size.Height is < 32 or > ProtectedPassportBackdrop.MaxEdge)
            throw new ArgumentException("The portrait must be between 32 and 1600 pixels on each side.");
        var copy = image.Clone(size, PixelFormat.Format32bppArgb);
        bool transferred = false;
        try
        {
            var bits = copy.LockBits(size, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                int stride = size.Width * 4;
                var original = new byte[stride * size.Height];
                for (int row = 0; row < size.Height; row++)
                    Marshal.Copy(IntPtr.Add(bits.Scan0, row * bits.Stride), original, row * stride, stride);
                var output = ProtectedPassportBackdrop.CreateCutout(original, size.Width, size.Height, outline, out removed);
                if (output == null) return null;
                for (int row = 0; row < size.Height; row++)
                    Marshal.Copy(output, row * stride, IntPtr.Add(bits.Scan0, row * bits.Stride), stride);
            }
            finally { copy.UnlockBits(bits); }
            transferred = true;
            return copy;
        }
        finally { if (!transferred) copy.Dispose(); }
    }
}
