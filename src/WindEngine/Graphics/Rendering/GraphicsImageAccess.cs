using System.Buffers.Binary;
using WindEngine.Graphics.Imaging;

namespace WindEngine.Graphics.Rendering;

/// <summary>Validates transfers and passes physical regions to the pixel owner or device.</summary>
public abstract class GraphicsImageAccess
{
    public abstract DeviceImage CreateImage(int width, int height);

    protected internal abstract bool IsDisposed { get; }

    protected void ValidateSize(int width, int height)
    {
        BclCompat.ThrowIfDisposed(IsDisposed, this);
        BclCompat.ThrowIfNegativeOrZero(width);
        BclCompat.ThrowIfNegativeOrZero(height);
        _ = checked(width * height);
    }

    protected DeviceImage RequireDevice(Image image)
    {
        BclCompat.ThrowIfDisposed(IsDisposed, this);
        BclCompat.ThrowIfNull(image);
        BclCompat.ThrowIfDisposed(image.IsDisposed, image);
        if (image.GetRenderSource() is not DeviceImage device || !ReferenceEquals(device.GraphicsDriver, this))
            throw new ArgumentException("Expected an image owned by this device.", nameof(image));
        if (device.HasLock) throw new InvalidOperationException("Unlock the image before using the texture.");
        return device;
    }

    public ImageView CreateImage(Image parent, int s, int t, int width, int height)
    {
        if (parent?.AssetOwner is not { } asset || parent.IsResident || !ReferenceEquals(asset.Driver, this) || IsDisposed || parent.IsDisposed)
            RequireDevice(parent);
        return new ImageView(parent, s, t, width, height);
    }

    public DeviceImage CreateImageCopy(Image image)
    {
        var device = RequireDevice(image);
        var source = image.PixelSource;
        var region = image.TextureRegion;
        var pixels = BclCompat.AllocateUninitializedArray<int>(checked(region.Width * region.Height));
        if (source != null) source.Read(region, pixels);
        else ReadDeviceImage(device, region, pixels);
        var copy = CreateImage(region.Width, region.Height);
        try { WriteDeviceImage(copy, new Rect(0, 0, region.Width, region.Height), pixels); return copy; }
        catch { copy.Dispose(); throw; }
    }

    public void GetImageData(Image image, int[] data)
    {
        BclCompat.ThrowIfNull(data);
        var device = RequireDevice(image);
        if (image.PixelSource is { } source) source.Read(image.TextureRegion, data);
        else if (data.Length != 0) ReadDeviceImage(device, image.TextureRegion, data);
    }

    public void SetImageData(Image image, int[] data) => SetImageData(image, null, data);

    public void SetImageData(Image image, Rect? destination, Array data)
    {
        BclCompat.ThrowIfNull(data);
        var device = RequireDevice(image);
        if (device.ActualSampleCount > 1)
            throw new NotSupportedException("Multisampled targets can only be updated by drawing.");
        var rect = destination ?? new Rect(0, 0, image.PixelWidth, image.PixelHeight);
        if (rect.X < 0 || rect.Y < 0 || rect.Width < 0 || rect.Height < 0 ||
            rect.Width > image.PixelWidth - rect.X || rect.Height > image.PixelHeight - rect.Y)
            throw new ArgumentOutOfRangeException(nameof(destination));
        if (rect.Width == 0 || rect.Height == 0) return;
        int count = checked(rect.Width * rect.Height);
        int required = data switch
        {
            byte[] => checked(count * 4),
            int[] or ushort[] => count,
            _ => throw new NotSupportedException($"Unsupported texture data type: {data.GetType()}.")
        };
        if (data.Length < required) throw new ArgumentException("Not enough pixels for the upload region.", nameof(data));
        rect.X += image.TextureX;
        rect.Y += image.TextureY;
        if (image.PixelSource is { } source) source.Write(rect, data);
        else
        {
            WriteDeviceImage(device, rect, data);
            device.ReloadOwner?.ForgetSource();
        }
    }

    protected static byte[] ToRgba(Array data, Rect rect)
    {
        if (data is byte[] bytes) return ImagePixels.GetRgbaBytes(bytes, rect.Width, rect.Height);
        var result = BclCompat.AllocateUninitializedArray<byte>(checked(rect.Width * rect.Height * 4));
        ImagePixels.CopyUpload(data, new Rect(0, 0, rect.Width, rect.Height), rect.Width, result);
        return result;
    }

    protected static void CopyReadback(Rect region, Span<int> destination, int stride, ReadOnlySpan<byte> rgba)
    {
        for (int row = 0; row < region.Height && !destination.IsEmpty; row++)
        {
            int count = Math.Min(region.Width, destination.Length);
            var source = rgba.Slice(checked(((region.Y + row) * stride + region.X) * 4), count * 4);
            for (int i = 0; i < count; i++)
                destination[i] = BinaryPrimitives.ReadInt32LittleEndian(source[(i * 4)..]);
            destination = destination[count..];
        }
    }

    protected abstract void ReadDeviceImage(DeviceImage image, Rect region, int[] data);
    protected abstract void WriteDeviceImage(DeviceImage image, Rect destination, Array data);
}
