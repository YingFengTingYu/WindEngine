// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
#nullable enable
using WindEngine.Textures.Decoding.Colors;

namespace WindEngine.Textures.Decoding.Bitmaps;

internal ref struct BitmapView<TPixel>
    where TPixel : unmanaged, IPixel<TPixel>
{
    private Span<TPixel> _pixels;

    public BitmapView(Span<TPixel> pixels, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);

        var requiredLength = checked(width * height);
        if (pixels.Length < requiredLength)
        {
            throw new ArgumentException("Pixel span is too small for the bitmap dimensions.", nameof(pixels));
        }

        _pixels = pixels[..requiredLength];
        Width = width;
        Height = height;
    }

    public int Width { get; }

    public int Height { get; }

    public Span<TPixel> Pixels => _pixels;

    public Span<TPixel> GetRowSpan(int y)
    {
        if ((uint)y >= (uint)Height)
        {
            throw new ArgumentOutOfRangeException(nameof(y));
        }

        return _pixels.Slice(checked(y * Width), Width);
    }
}
