using WindEngine.Textures;

namespace WindEngine;

/// <summary>Common logical image access for drivers. Device methods receive the underlying image
/// after atlas offsets, immutable assets and copy-on-write have been handled.</summary>
public abstract class GraphicsImageAccess
{
    public abstract DeviceImage CreateImage(int width, int height);

    public DeviceImage CreateImageCopy(Image image) =>
        AssetImage.TryCopy(this, image, out var copy) ? copy : CopyDeviceImage(image);

    public void GetImageData(Image image, int[] data)
    {
        if (!AssetImage.Read(this, image, data)) ReadDeviceImage(image, data);
    }

    public void SetImageData(Image image, int[] data)
    {
        if (!AssetImage.Write(this, image, null, data)) WriteDeviceImage(image, data);
    }

    public void SetImageData(Image image, Rect? destination, Array data)
    {
        if (!AssetImage.Write(this, image, destination, data)) WriteDeviceImage(image, destination, data);
    }

    protected abstract void ReadDeviceImage(Image image, int[] data);
    protected virtual void WriteDeviceImage(Image image, int[] data) => WriteDeviceImage(image, null, data);
    protected abstract void WriteDeviceImage(Image image, Rect? destination, Array data);

    protected virtual (int Width, int Height) CopySize(Image image) => (image.GetWidth(), image.GetHeight());

    protected virtual DeviceImage CopyDeviceImage(Image image)
    {
        var (width, height) = CopySize(image);
        var data = new int[checked(width * height)];
        ReadDeviceImage(image, data);
        var copy = CreateImage(width, height);
        try
        {
            WriteDeviceImage(copy, data);
            return copy;
        }
        catch { copy.Dispose(); throw; }
    }
}
