// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
#nullable enable
namespace WindEngine.Textures.Decoding.Colors;

internal struct Rgba8UNorm(byte red, byte green, byte blue, byte alpha = 255)
    : IPixel<Rgba8UNorm>
{
    public byte Red = red;
    public byte Green = green;
    public byte Blue = blue;
    public byte Alpha = alpha;

    public static Rgba8UNorm FromRgba8UNorm(Rgba8UNorm value)
    {
        return value;
    }

    public static Rgba8UNorm FromRgba16UNorm(Rgba16UNorm value)
    {
        return new Rgba8UNorm(
            RgbaColorConversions.ToUNorm8(value.Red),
            RgbaColorConversions.ToUNorm8(value.Green),
            RgbaColorConversions.ToUNorm8(value.Blue),
            RgbaColorConversions.ToUNorm8(value.Alpha));
    }

    public static Rgba8UNorm FromRgba16SNorm(Rgba16SNorm value)
    {
        return new Rgba8UNorm(
            RgbaColorConversions.ToUNorm8(value.Red),
            RgbaColorConversions.ToUNorm8(value.Green),
            RgbaColorConversions.ToUNorm8(value.Blue),
            RgbaColorConversions.ToUNorm8(value.Alpha));
    }

    public static Rgba8UNorm FromRgba16Float(Rgba16Float value)
    {
        return new Rgba8UNorm(
            RgbaColorConversions.ToUNorm8(value.Red),
            RgbaColorConversions.ToUNorm8(value.Green),
            RgbaColorConversions.ToUNorm8(value.Blue),
            RgbaColorConversions.ToUNorm8(value.Alpha));
    }

    public static Rgba32Float ToRgba32Float(Rgba8UNorm value)
    {
        return new Rgba32Float(
            RgbaColorConversions.ToFloat(value.Red),
            RgbaColorConversions.ToFloat(value.Green),
            RgbaColorConversions.ToFloat(value.Blue),
            RgbaColorConversions.ToFloat(value.Alpha));
    }

    public static Rgba8UNorm FromRgba32Float(Rgba32Float value)
    {
        return new Rgba8UNorm(
            RgbaColorConversions.FloatToUNorm8(value.Red),
            RgbaColorConversions.FloatToUNorm8(value.Green),
            RgbaColorConversions.FloatToUNorm8(value.Blue),
            RgbaColorConversions.FloatToUNorm8(value.Alpha));
    }
}
