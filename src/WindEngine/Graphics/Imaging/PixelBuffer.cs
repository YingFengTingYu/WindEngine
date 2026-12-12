using WindEngine.Graphics.Rendering;
namespace WindEngine.Graphics.Imaging;

/// <summary>Tightly packed, top-down, premultiplied ARGB pixels. No drawing or device state.</summary>
public sealed class PixelBuffer
{
    public int Width { get; }
    public int Height { get; }
    public int[] Pixels { get; }

    public PixelBuffer(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        Width = width;
        Height = height;
        Pixels = new int[checked(width * height)];
    }

    public Span<int> Row(int y)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)y, (uint)Height);
        return Pixels.AsSpan(y * Width, Width);
    }

    // Public device transfers use packed ABGR.
    internal static void SwapRedBlue(Span<int> pixels)
    {
        foreach (ref int value in pixels)
        {
            uint p = (uint)value;
            value = (int)((p & 0xff00ff00) | ((p & 255) << 16) | ((p >> 16) & 255));
        }
    }

    public void Upload(IGraphicsDriver driver, DeviceImage texture)
    {
        if (texture.TextureWidth != Width || texture.TextureHeight != Height)
            throw new ArgumentException("Buffer and texture dimensions must match.", nameof(texture));
        int[] data = (int[])Pixels.Clone();
        SwapRedBlue(data);
        driver.SetImageData(texture, data);
    }
}
