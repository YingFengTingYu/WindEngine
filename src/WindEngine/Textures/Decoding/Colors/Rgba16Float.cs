// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
#nullable enable
namespace WindEngine.Textures.Decoding.Colors;

internal struct Rgba16Float
    : IPixel<Rgba16Float>
{
    public Half Red;
    public Half Green;
    public Half Blue;
    public Half Alpha;

    public Rgba16Float(Half red, Half green, Half blue, Half alpha)
    {
        Red = red;
        Green = green;
        Blue = blue;
        Alpha = alpha;
    }

    public Rgba16Float(float red, float green, float blue, float alpha = 1f)
        : this((Half)red, (Half)green, (Half)blue, (Half)alpha)
    {
    }

    public static Rgba16Float FromRgba8UNorm(Rgba8UNorm value)
    {
        return new Rgba16Float(
            RgbaColorConversions.ToHalf(value.Red),
            RgbaColorConversions.ToHalf(value.Green),
            RgbaColorConversions.ToHalf(value.Blue),
            RgbaColorConversions.ToHalf(value.Alpha));
    }

    public static Rgba16Float FromRgba16UNorm(Rgba16UNorm value)
    {
        return new Rgba16Float(
            RgbaColorConversions.ToHalf(value.Red),
            RgbaColorConversions.ToHalf(value.Green),
            RgbaColorConversions.ToHalf(value.Blue),
            RgbaColorConversions.ToHalf(value.Alpha));
    }

    public static Rgba16Float FromRgba16SNorm(Rgba16SNorm value)
    {
        return new Rgba16Float(
            RgbaColorConversions.ToHalf(value.Red),
            RgbaColorConversions.ToHalf(value.Green),
            RgbaColorConversions.ToHalf(value.Blue),
            RgbaColorConversions.ToHalf(value.Alpha));
    }

    public static Rgba16Float FromRgba16Float(Rgba16Float value)
    {
        return value;
    }

    public static Rgba16Float FromRgba32Float(Rgba32Float value)
    {
        return new Rgba16Float(value.Red, value.Green, value.Blue, value.Alpha);
    }
}
