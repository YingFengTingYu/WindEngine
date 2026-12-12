// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
#nullable enable
namespace WindEngine.Textures.Decoding.Colors;

internal struct Rgba32UNorm(uint red, uint green, uint blue, uint alpha = uint.MaxValue)
    : IPixel<Rgba32UNorm>
{
    public uint Red = red;
    public uint Green = green;
    public uint Blue = blue;
    public uint Alpha = alpha;

    public static Rgba32UNorm FromRgba8UNorm(Rgba8UNorm value)
    {
        return new Rgba32UNorm(
            RgbaColorConversions.ToUNorm32(value.Red),
            RgbaColorConversions.ToUNorm32(value.Green),
            RgbaColorConversions.ToUNorm32(value.Blue),
            RgbaColorConversions.ToUNorm32(value.Alpha));
    }

    public static Rgba32UNorm FromRgba16UNorm(Rgba16UNorm value)
    {
        return new Rgba32UNorm(
            RgbaColorConversions.ToUNorm32(value.Red),
            RgbaColorConversions.ToUNorm32(value.Green),
            RgbaColorConversions.ToUNorm32(value.Blue),
            RgbaColorConversions.ToUNorm32(value.Alpha));
    }

    public static Rgba32UNorm FromRgba16SNorm(Rgba16SNorm value)
    {
        return new Rgba32UNorm(
            RgbaColorConversions.ToUNorm32(value.Red),
            RgbaColorConversions.ToUNorm32(value.Green),
            RgbaColorConversions.ToUNorm32(value.Blue),
            RgbaColorConversions.ToUNorm32(value.Alpha));
    }

    public static Rgba32UNorm FromRgba16Float(Rgba16Float value)
    {
        return new Rgba32UNorm(
            RgbaColorConversions.ToUNorm32(value.Red),
            RgbaColorConversions.ToUNorm32(value.Green),
            RgbaColorConversions.ToUNorm32(value.Blue),
            RgbaColorConversions.ToUNorm32(value.Alpha));
    }

    public static Rgba32UNorm FromRgba32Float(Rgba32Float value)
    {
        return new Rgba32UNorm(
            RgbaColorConversions.FloatToUNorm32(value.Red),
            RgbaColorConversions.FloatToUNorm32(value.Green),
            RgbaColorConversions.FloatToUNorm32(value.Blue),
            RgbaColorConversions.FloatToUNorm32(value.Alpha));
    }
}
