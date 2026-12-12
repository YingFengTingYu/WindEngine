// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
#nullable enable
namespace WindEngine.Textures.Decoding.Colors;

internal struct Rgba16SNorm(short red, short green, short blue, short alpha = short.MaxValue)
    : IPixel<Rgba16SNorm>
{
    public short Red = red;
    public short Green = green;
    public short Blue = blue;
    public short Alpha = alpha;

    public static Rgba16SNorm FromRgba8UNorm(Rgba8UNorm value)
    {
        return new Rgba16SNorm(
            RgbaColorConversions.ToSNorm16(value.Red),
            RgbaColorConversions.ToSNorm16(value.Green),
            RgbaColorConversions.ToSNorm16(value.Blue),
            RgbaColorConversions.ToSNorm16(value.Alpha));
    }

    public static Rgba16SNorm FromRgba16UNorm(Rgba16UNorm value)
    {
        return new Rgba16SNorm(
            RgbaColorConversions.ToSNorm16(value.Red),
            RgbaColorConversions.ToSNorm16(value.Green),
            RgbaColorConversions.ToSNorm16(value.Blue),
            RgbaColorConversions.ToSNorm16(value.Alpha));
    }

    public static Rgba16SNorm FromRgba16SNorm(Rgba16SNorm value)
    {
        return value;
    }

    public static Rgba16SNorm FromRgba16Float(Rgba16Float value)
    {
        return new Rgba16SNorm(
            RgbaColorConversions.ToSNorm16(value.Red),
            RgbaColorConversions.ToSNorm16(value.Green),
            RgbaColorConversions.ToSNorm16(value.Blue),
            RgbaColorConversions.ToSNorm16(value.Alpha));
    }

    public static Rgba16SNorm FromRgba32Float(Rgba32Float value)
    {
        return new Rgba16SNorm(
            RgbaColorConversions.FloatToSNorm16(value.Red),
            RgbaColorConversions.FloatToSNorm16(value.Green),
            RgbaColorConversions.FloatToSNorm16(value.Blue),
            RgbaColorConversions.FloatToSNorm16(value.Alpha));
    }
}
