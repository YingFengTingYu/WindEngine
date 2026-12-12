using WindEngine.Textures;

namespace WindEngine;

/// <summary>Common logical image access for drivers. Device methods receive the underlying image
/// after atlas offsets, immutable assets and copy-on-write have been handled.</summary>
public abstract class GraphicsImageAccess
{
    public abstract DeviceImage CreateImage(int width, int height);

    public DeviceImage CreateImageCopy(Image image)
    {
        if (AssetImage.TryCopy(this, image, out var copy)) return copy;
        if (image is not ImageView) return CopyDeviceImage(image);
        int width = image.MaxS - image.S, height = image.MaxT - image.T;
        int[] data = new int[checked(width * height)];
        GetImageData(image, data);
        copy = CreateImage(width, height);
        try { SetImageData(copy, data); return copy; }
        catch { copy.Dispose(); throw; }
    }

    public void GetImageData(Image image, int[] data)
    {
        if (AssetImage.Read(this, image, data)) return;
        if (image is not ImageView) { ReadDeviceImage(image, data); return; }
        var root = image.GetRenderSource();
        int width = image.MaxS - image.S, height = image.MaxT - image.T;
        int[] page = new int[checked(root.TextureWidth * root.TextureHeight)];
        ReadDeviceImage(root, page);
        for (int y = 0, offset = 0; y < height && offset < data.Length; y++, offset += width)
            page.AsSpan((y + image.TextureY) * root.TextureWidth + image.TextureX, Math.Min(width, data.Length - offset))
                .CopyTo(data.AsSpan(offset));
    }

    public void SetImageData(Image image, int[] data)
    {
        if (image is ImageView) SetImageData(image, null, data);
        else if (!AssetImage.Write(this, image, null, data)) WriteDeviceImage(image, data);
    }

    public void SetImageData(Image image, Rect? destination, Array data)
    {
        if (AssetImage.Write(this, image, destination, data)) return;
        if (image is ImageView)
        {
            int width = image.MaxS - image.S, height = image.MaxT - image.T;
            var rect = destination ?? new Rect(0, 0, width, height);
            if (rect.X < 0 || rect.Y < 0 || rect.Width < 0 || rect.Height < 0 ||
                rect.Width > width - rect.X || rect.Height > height - rect.Y)
                throw new ArgumentOutOfRangeException(nameof(destination));
            destination = new Rect(image.TextureX + rect.X, image.TextureY + rect.Y, rect.Width, rect.Height);
            image = image.GetRenderSource();
        }
        WriteDeviceImage(image, destination, data);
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
