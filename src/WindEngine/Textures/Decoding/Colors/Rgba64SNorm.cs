// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
#nullable enable
namespace WindEngine.Textures.Decoding.Colors;

internal struct Rgba64SNorm(long red, long green, long blue, long alpha = long.MaxValue)
    : IPixel<Rgba64SNorm>
{
    public long Red = red;
    public long Green = green;
    public long Blue = blue;
    public long Alpha = alpha;

    public static Rgba64SNorm FromRgba8UNorm(Rgba8UNorm value)
    {
        return new Rgba64SNorm(
            RgbaColorConversions.ToSInt64(value.Red),
            RgbaColorConversions.ToSInt64(value.Green),
            RgbaColorConversions.ToSInt64(value.Blue),
            RgbaColorConversions.ToSInt64(value.Alpha));
    }

    public static Rgba64SNorm FromRgba16UNorm(Rgba16UNorm value)
    {
        return new Rgba64SNorm(
            RgbaColorConversions.ToSInt64(value.Red),
            RgbaColorConversions.ToSInt64(value.Green),
            RgbaColorConversions.ToSInt64(value.Blue),
            RgbaColorConversions.ToSInt64(value.Alpha));
    }

    public static Rgba64SNorm FromRgba16SNorm(Rgba16SNorm value)
    {
        return new Rgba64SNorm(
            RgbaColorConversions.ToSInt64(value.Red),
            RgbaColorConversions.ToSInt64(value.Green),
            RgbaColorConversions.ToSInt64(value.Blue),
            RgbaColorConversions.ToSInt64(value.Alpha));
    }

    public static Rgba64SNorm FromRgba16Float(Rgba16Float value)
    {
        return new Rgba64SNorm(
            RgbaColorConversions.ToSInt64(value.Red),
            RgbaColorConversions.ToSInt64(value.Green),
            RgbaColorConversions.ToSInt64(value.Blue),
            RgbaColorConversions.ToSInt64(value.Alpha));
    }

    public static Rgba64SNorm FromRgba32Float(Rgba32Float value)
    {
        return new Rgba64SNorm(
            RgbaColorConversions.ToSInt64(value.Red),
            RgbaColorConversions.ToSInt64(value.Green),
            RgbaColorConversions.ToSInt64(value.Blue),
            RgbaColorConversions.ToSInt64(value.Alpha));
    }
}
