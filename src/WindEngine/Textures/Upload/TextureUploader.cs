using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace WindEngine.Textures;

internal static class TextureUploader
{
    internal static DeviceImage Upload(IGraphicsDriver driver, PreparedTexture texture)
    {
        if (texture.Native) return UploadNative((IAssetTextureDriver)driver, texture);
        var mip = texture.Levels[0];
        var pixels = texture.Data.Slice((int)mip.Offset, mip.Length);
        var image = driver.CreateImage(mip.Width, mip.Height);
        try
        {
            byte[] bytes = MemoryMarshal.TryGetArray(pixels, out var segment) && segment.Offset == 0 && segment.Count == segment.Array.Length
                ? segment.Array : pixels.ToArray();
            driver.SetImageData(image, null, bytes);
            return image;
        }
        catch { image.Dispose(); throw; }
    }

    internal static DeviceImage UploadNative(IAssetTextureDriver driver, PreparedTexture texture)
        => driver.CreateAssetTexture(texture.Encoding, texture.Levels, texture.Data);
}
