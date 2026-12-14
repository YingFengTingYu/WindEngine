using System.Buffers.Binary;
using System.Runtime.InteropServices;
using WindEngine.Graphics.Imaging;

namespace WindEngine.Textures;

internal delegate void ReadTextureRegion(Rect region, Span<byte> destination);

// Children keep this logical parent when an immutable backing texture is replaced.
internal sealed class AssetImage(DeviceImage owner, int width, int height,
    ReadTextureRegion reload, bool compressed = false)
    : Image(owner, 0, 0, width, height), IImagePixelSource
{
    private ReadTextureRegion readSource = reload;
    private bool disposed;

    public override bool IsDisposed => disposed || base.IsDisposed;

    internal override IImagePixelSource PixelSource
    {
        get
        {
            if (compressed) throw new NotSupportedException("A block-compressed asset texture does not expose CPU pixels.");
            return readSource == null ? null : this;
        }
    }

    void IImagePixelSource.Read(Rect region, Span<int> destination)
    {
        if (destination.IsEmpty) return;
        var pixels = destination[..Math.Min(destination.Length, checked(region.Width * region.Height))];
        readSource(region, MemoryMarshal.AsBytes(pixels));
        if (!BitConverter.IsLittleEndian) BclCompat.ReverseEndianness(pixels, pixels);
    }

    void IImagePixelSource.Write(Rect region, Array data)
    {
        var old = (DeviceImage)ParentImage;
        var driver = old.GraphicsDriver;
        int width = old.PixelWidth, height = old.PixelHeight;
        if (region.Width != width || region.Height != height)
        {
            var page = BclCompat.AllocateUninitializedArray<byte>(checked(width * height * 4));
            readSource(new Rect(0, 0, width, height), page);
            ImagePixels.CopyUpload(data, region, width, page);
            data = page;
        }

        var replacement = driver.CreateImage(width, height);
        try { driver.SetImageData(replacement, null, data); }
        catch { replacement.Dispose(); throw; }
        ReplaceParent(replacement);
        readSource = null;
        old.Dispose();
    }

    public override void Dispose()
    {
        if (disposed) return;
        disposed = true;
        readSource = null;
        ParentImage.Dispose();
    }
}
