using System.Runtime.Versioning;
using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;

internal static class WinRtVideoMetadata
{
    /// <summary>Only query OS device metadata. Never access an item, ID, name, capture object or frame.</summary>
    [SupportedOSPlatform("windows10.0.17763")]
    internal static async Task<bool> AnyAdvertisedAsync()
    {
        var advertised = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
        return advertised.Count > 0;
    }

    /// <summary>Decode a fixed synthetic still to validate the BGRA byte contract only, not capture or preview.</summary>
    [SupportedOSPlatform("windows10.0.17763")]
    internal static async Task<bool> CheckPrerecordedBgraAsync()
    {
        byte[] fixture = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAFElEQVR4nGP4z8DwHwyBNBAw/AcAR8oI+ItOQ4UAAAAASUVORK5CYII=");
        using var local = new MemoryStream(fixture, writable: false);
        using var projected = local.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(BitmapDecoder.PngDecoderId, projected);
        if (decoder.PixelWidth != 2 || decoder.PixelHeight != 2) return false;
        var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight,
            new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        return pixels.DetachPixelData().AsSpan().SequenceEqual(new byte[]
        {
            0, 0, 255, 255, 0, 255, 0, 255,
            255, 0, 0, 255, 0, 255, 255, 255
        });
    }
}
