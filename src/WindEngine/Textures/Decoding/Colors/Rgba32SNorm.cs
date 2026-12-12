// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
#nullable enable
namespace WindEngine.Textures.Decoding.Colors;

internal struct Rgba32SNorm(int red, int green, int blue, int alpha = int.MaxValue)
    : IPixel<Rgba32SNorm>
{
    public int Red = red;
    public int Green = green;
    public int Blue = blue;
    public int Alpha = alpha;

    public static Rgba32SNorm FromRgba8UNorm(Rgba8UNorm value)
    {
        return new Rgba32SNorm(
            RgbaColorConversions.ToSNorm32(value.Red),
            RgbaColorConversions.ToSNorm32(value.Green),
            RgbaColorConversions.ToSNorm32(value.Blue),
            RgbaColorConversions.ToSNorm32(value.Alpha));
    }

    public static Rgba32SNorm FromRgba16UNorm(Rgba16UNorm value)
    {
        return new Rgba32SNorm(
            RgbaColorConversions.ToSNorm32(value.Red),
            RgbaColorConversions.ToSNorm32(value.Green),
            RgbaColorConversions.ToSNorm32(value.Blue),
            RgbaColorConversions.ToSNorm32(value.Alpha));
    }

    public static Rgba32SNorm FromRgba16SNorm(Rgba16SNorm value)
    {
        return new Rgba32SNorm(
            RgbaColorConversions.ToSNorm32(value.Red),
            RgbaColorConversions.ToSNorm32(value.Green),
            RgbaColorConversions.ToSNorm32(value.Blue),
            RgbaColorConversions.ToSNorm32(value.Alpha));
    }

    public static Rgba32SNorm FromRgba16Float(Rgba16Float value)
    {
        return new Rgba32SNorm(
            RgbaColorConversions.ToSNorm32(value.Red),
            RgbaColorConversions.ToSNorm32(value.Green),
            RgbaColorConversions.ToSNorm32(value.Blue),
            RgbaColorConversions.ToSNorm32(value.Alpha));
    }

    public static Rgba32SNorm FromRgba32Float(Rgba32Float value)
    {
        return new Rgba32SNorm(
            RgbaColorConversions.FloatToSNorm32(value.Red),
            RgbaColorConversions.FloatToSNorm32(value.Green),
            RgbaColorConversions.FloatToSNorm32(value.Blue),
            RgbaColorConversions.FloatToSNorm32(value.Alpha));
    }
}
