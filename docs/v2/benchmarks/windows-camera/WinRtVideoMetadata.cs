using System.Runtime.Versioning;
using Windows.Devices.Enumeration;

internal static class WinRtVideoMetadata
{
    /// <summary>Only query OS device metadata. Never access an item, ID, name, capture object or frame.</summary>
    [SupportedOSPlatform("windows10.0.17763")]
    internal static async Task<bool> AnyAdvertisedAsync()
    {
        var advertised = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
        return advertised.Count > 0;
    }
}
