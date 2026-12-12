using System.Buffers.Binary;
using WindEngine.Graphics.Imaging;
using WindEngine.Textures;

namespace WindEngine.Graphics.Rendering;

/// <summary>Common logical image access for drivers. Device methods receive the underlying image
/// after atlas offsets, immutable assets and copy-on-write have been handled.</summary>
public abstract class GraphicsImageAccess
{
    public abstract DeviceImage CreateImage(int width, int height);

    protected internal abstract bool IsDisposed { get; }

    protected void ValidateSize(int width, int height)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        _ = checked(width * height);
    }

    protected DeviceImage RequireDevice(Image image)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ArgumentNullException.ThrowIfNull(image);
        ObjectDisposedException.ThrowIf(image.IsDisposed, image);
        if (image.GetRenderSource() is not DeviceImage device || !ReferenceEquals(device.GraphicsDriver, this))
            throw new ArgumentException("Expected an image owned by this device.", nameof(image));
        if (device.HasLock) throw new InvalidOperationException("Unlock the image before using the texture.");
        return device;
    }

    public ImageView CreateImage(Image parent, int s, int t, int width, int height)
    {
        RequireDevice(parent);
        return new ImageView(parent, s, t, width, height);
    }

    public DeviceImage CreateImageCopy(Image image)
    {
        RequireDevice(image);
        if (AssetImage.TryCopy(this, image, out var copy)) return copy;
        if (image is not ImageView) return CopyDeviceImage(image);
        int width = image.PixelWidth, height = image.PixelHeight;
        int[] data = new int[checked(width * height)];
        GetImageData(image, data);
        copy = CreateImage(width, height);
        try { SetImageData(copy, data); return copy; }
        catch { copy.Dispose(); throw; }
    }

    public void GetImageData(Image image, int[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        RequireDevice(image);
        if (AssetImage.Read(this, image, data)) return;
        if (image is not ImageView) { ReadDeviceImage(image, data); return; }
        var root = image.GetRenderSource();
        int width = image.PixelWidth, height = image.PixelHeight;
        int[] page = new int[checked(root.TextureWidth * root.TextureHeight)];
        ReadDeviceImage(root, page);
        for (int y = 0, offset = 0; y < height && offset < data.Length; y++, offset += width)
            page.AsSpan((y + image.TextureY) * root.TextureWidth + image.TextureX, Math.Min(width, data.Length - offset))
                .CopyTo(data.AsSpan(offset));
    }

    public void SetImageData(Image image, int[] data) => SetImageData(image, null, data);

    public void SetImageData(Image image, Rect? destination, Array data)
    {
        ArgumentNullException.ThrowIfNull(data);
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
        // Validate before copy-on-write so an invalid transfer never detaches an asset.
        if (AssetImage.Write(this, image, rect, data)) return;
        rect.X += image.TextureX;
        rect.Y += image.TextureY;
        WriteDeviceImage(device, rect, data);
    }

    protected static byte[] ToRgba(Array data, Rect rect)
    {
        int count = checked(rect.Width * rect.Height);
        if (data is byte[] bytes) return ImagePixels.GetRgbaBytes(bytes, rect.Width, rect.Height);
        byte[] result = new byte[checked(count * 4)];
        if (data is int[] packed)
        {
            for (int i = 0; i < count; i++)
                BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(i * 4), packed[i]);
        }
        else
        {
            var rgb = (ushort[])data;
            for (int i = 0, dst = 0; i < count; i++, dst += 4)
            {
                int pixel = rgb[i];
                result[dst] = (byte)((pixel >> 11) * 255 / 31);
                result[dst + 1] = (byte)(((pixel >> 5) & 63) * 255 / 63);
                result[dst + 2] = (byte)((pixel & 31) * 255 / 31);
                result[dst + 3] = 255;
            }
        }
        return result;
    }

    protected static void CopyReadback(Image image, Span<int> destination, int stride, ReadOnlySpan<byte> rgba)
    {
        int x = image.TextureX, y = image.TextureY;
        for (int row = 0; row < image.PixelHeight && !destination.IsEmpty; row++)
        {
            int count = Math.Min(image.PixelWidth, destination.Length);
            var source = rgba.Slice(checked(((y + row) * stride + x) * 4), count * 4);
            for (int i = 0; i < count; i++)
                destination[i] = BinaryPrimitives.ReadInt32LittleEndian(source[(i * 4)..]);
            destination = destination[count..];
        }
    }

    protected abstract void ReadDeviceImage(Image image, int[] data);
    protected abstract void WriteDeviceImage(Image image, Rect? destination, Array data);

    protected virtual DeviceImage CopyDeviceImage(Image image)
    {
        int width = image.PixelWidth, height = image.PixelHeight;
        var data = new int[checked(width * height)];
        ReadDeviceImage(image, data);
        var copy = CreateImage(width, height);
        try
        {
            SetImageData(copy, data);
            return copy;
        }
        catch { copy.Dispose(); throw; }
    }
}
