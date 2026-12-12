using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
namespace WindEngine.Textures;

// Atlas children retain this logical view even when a first write replaces its physical texture.
internal sealed class AssetImage(DeviceImage owner, int width, int height, Func<byte[]> reload, bool compressed = false)
    : Image(owner, 0, 0, width, height), IDisposable
{
    private Func<byte[]> readSource = reload;
    private bool disposed;

    private void CheckPixelAccess()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (compressed) throw new NotSupportedException("A block-compressed asset texture does not expose CPU pixels.");
    }
    public override bool IsDisposed => disposed || base.IsDisposed;
    public override void Dispose()
    {
        if (disposed) return;
        disposed = true;
        readSource = null;
        ParentImage.Dispose();
    }

    internal static byte[] Decode(PreparedTexture prepared)
    {
        if (!TextureLayout.IsPixelLayout(prepared.Encoding)) throw new NotSupportedException(prepared.Encoding);
        var mip = prepared.Levels[0];
        var input = prepared.Data.Span.Slice((int)mip.Offset, mip.Length);
        var result = new byte[checked(mip.Width * mip.Height * 4)];
        if (prepared.Encoding is "rgba8888" or "bgra8888")
        {
            input.CopyTo(result);
            if (prepared.Encoding == "bgra8888") PixelConverter.SwapRedBlue(result);
        }
        else if (prepared.Encoding is "argb4444" or "bgra4444" or "bgr565" or "argb1555")
        {
            var words = MemoryMarshal.Cast<byte, ushort>(input);
            bool rgb = prepared.Encoding == "bgr565";
            for (int i = 0; i < words.Length; i++)
            {
                int v = BitConverter.IsLittleEndian ? words[i] : BinaryPrimitives.ReverseEndianness(words[i]);
                int at = i * 4;
                if (prepared.Encoding == "argb1555")
                {
                    result[at] = PixelConverter.ExpandFive(v >> 10);
                    result[at+1] = PixelConverter.ExpandFive(v >> 5);
                    result[at+2] = PixelConverter.ExpandFive(v);
                    result[at+3] = (byte)((v >> 15) * 255);
                }
                else if (rgb)
                {
                    int r = v & 31, g = (v >> 5) & 63, b = v >> 11;
                    result[at] = (byte)((r<<3)|(r>>2)); result[at+1] = (byte)((g<<2)|(g>>4));
                    result[at+2] = (byte)((b<<3)|(b>>2)); result[at+3] = 255;
                }
                else
                {
                    bool argb = prepared.Encoding == "argb4444";
                    result[at] = PixelConverter.ExpandNibble(v >> (argb ? 8 : 4));
                    result[at+1] = PixelConverter.ExpandNibble(v >> (argb ? 4 : 8));
                    result[at+2] = PixelConverter.ExpandNibble(v >> (argb ? 0 : 12));
                    result[at+3] = PixelConverter.ExpandNibble(v >> (argb ? 12 : 0));
                }
            }
        }
        else TextureDecoder.Decode(prepared.Encoding, prepared.Data.Span, mip, 0, result);
        return result;
    }

    private static AssetImage Find(Image image, out int x, out int y)
    {
        x = y = 0;
        for (var node = image; node != null; node = node.ParentImage)
        {
            if (node is AssetImage asset) return asset;
            x += node.S; y += node.T;
        }
        return null;
    }

    internal static bool TryCopy(GraphicsImageAccess driver, Image image, out DeviceImage copy)
    {
        copy = null;
        var asset = Find(image, out _, out _);
        if (asset == null) return false;
        asset.CheckPixelAccess();
        int width = image.PixelWidth, height = image.PixelHeight;
        int[] pixels = new int[checked(width * height)];
        Read(driver, image, pixels);
        copy = driver.CreateImage(width, height);
        try { driver.SetImageData(copy, pixels); }
        catch { copy.Dispose(); throw; }
        return true;
    }

    internal static bool ReadImmutable(Image image, int[] data)
    {
        var asset = Find(image, out _, out _);
        if (asset == null) return false;
        asset.CheckPixelAccess();
        return asset.readSource != null && Read(null, image, data);
    }

    internal static bool Read(GraphicsImageAccess driver, Image image, int[] data)
    {
        var asset = Find(image, out int x, out int y);
        if (asset == null) return false;
        asset.CheckPixelAccess();
        var parent = asset.ParentImage;
        int stride = parent.TextureWidth;
        int width = image.PixelWidth, height = image.PixelHeight;
        int[] gpuPixels = null;
        var bytes = asset.readSource?.Invoke();
        if (bytes == null)
        {
            if (x == 0 && y == 0 && width == stride && height == parent.TextureHeight && data.Length == checked(width * height))
            {
                driver.GetImageData(parent, data);
                return true;
            }
            gpuPixels = new int[checked(stride * parent.TextureHeight)];
            driver.GetImageData(parent, gpuPixels);
        }
        ReadOnlySpan<int> pixels = bytes != null ? MemoryMarshal.Cast<byte, int>(bytes) : gpuPixels;
        // RGBA bytes map to a numeric ABGR word; driver readback already supplies those values.
        bool swap = bytes != null && !BitConverter.IsLittleEndian;
        for (int i = 0; i < height && i * width < data.Length; i++)
        {
            int count = Math.Min(width, data.Length - i * width);
            var row = pixels.Slice((y + i) * stride + x, count);
            var destination = data.AsSpan(i * width, count);
            if (swap) BinaryPrimitives.ReverseEndianness(row, destination);
            else row.CopyTo(destination);
        }
        return true;
    }

    internal static bool Write(GraphicsImageAccess driver, Image image, Rect? destination, Array data)
    {
        var asset = Find(image, out int x, out int y);
        if (asset == null) return false;
        asset.CheckPixelAccess();
        int width = image.PixelWidth, height = image.PixelHeight;
        var rect = destination ?? new Rect(0, 0, width, height);
        if (rect.X < 0 || rect.Y < 0 || rect.Width < 0 || rect.Height < 0 ||
            rect.X > width-rect.Width || rect.Y > height-rect.Height) throw new ArgumentOutOfRangeException(nameof(destination));
        rect.X += x; rect.Y += y;
        if (asset.readSource == null) driver.SetImageData(asset.ParentImage, rect, data);
        else
        {
            var old = asset.ParentImage;
            var replacement = driver.CreateImage(old.TextureWidth, old.TextureHeight);
            try
            {
                if (rect.X != 0 || rect.Y != 0 || rect.Width != old.TextureWidth || rect.Height != old.TextureHeight)
                    driver.SetImageData(replacement, null, asset.readSource());
                driver.SetImageData(replacement, rect, data);
            }
            catch { replacement.Dispose(); throw; }
            asset.ReplaceParent(replacement);
            asset.readSource = null;
            old.Dispose();
        }
        return true;
    }
}
