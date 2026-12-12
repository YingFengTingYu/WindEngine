// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
#nullable enable
namespace WindEngine.Textures.Decoding.Colors;

internal struct Rgba8SNorm(sbyte red, sbyte green, sbyte blue, sbyte alpha = sbyte.MaxValue)
    : IPixel<Rgba8SNorm>
{
    public sbyte Red = red;
    public sbyte Green = green;
    public sbyte Blue = blue;
    public sbyte Alpha = alpha;

    public static Rgba8SNorm FromRgba8UNorm(Rgba8UNorm value)
    {
        return new Rgba8SNorm(
            RgbaColorConversions.ToSNorm8(value.Red),
            RgbaColorConversions.ToSNorm8(value.Green),
            RgbaColorConversions.ToSNorm8(value.Blue),
            RgbaColorConversions.ToSNorm8(value.Alpha));
    }

    public static Rgba8SNorm FromRgba16UNorm(Rgba16UNorm value)
    {
        return new Rgba8SNorm(
            RgbaColorConversions.ToSNorm8(value.Red),
            RgbaColorConversions.ToSNorm8(value.Green),
            RgbaColorConversions.ToSNorm8(value.Blue),
            RgbaColorConversions.ToSNorm8(value.Alpha));
    }

    public static Rgba8SNorm FromRgba16SNorm(Rgba16SNorm value)
    {
        return new Rgba8SNorm(
            RgbaColorConversions.ToSNorm8(value.Red),
            RgbaColorConversions.ToSNorm8(value.Green),
            RgbaColorConversions.ToSNorm8(value.Blue),
            RgbaColorConversions.ToSNorm8(value.Alpha));
    }

    public static Rgba8SNorm FromRgba16Float(Rgba16Float value)
    {
        return new Rgba8SNorm(
            RgbaColorConversions.ToSNorm8(value.Red),
            RgbaColorConversions.ToSNorm8(value.Green),
            RgbaColorConversions.ToSNorm8(value.Blue),
            RgbaColorConversions.ToSNorm8(value.Alpha));
    }

    public static Rgba8SNorm FromRgba32Float(Rgba32Float value)
    {
        return new Rgba8SNorm(
            RgbaColorConversions.FloatToSNorm8(value.Red),
            RgbaColorConversions.FloatToSNorm8(value.Green),
            RgbaColorConversions.FloatToSNorm8(value.Blue),
            RgbaColorConversions.FloatToSNorm8(value.Alpha));
    }
}
