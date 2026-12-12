// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
#nullable enable
namespace WindEngine.Textures.Decoding.Colors;

internal struct Rgba64Float(double red, double green, double blue, double alpha = 1d)
    : IPixel<Rgba64Float>
{
    public double Red = red;
    public double Green = green;
    public double Blue = blue;
    public double Alpha = alpha;

    public static Rgba64Float FromRgba8UNorm(Rgba8UNorm value)
    {
        return new Rgba64Float(
            RgbaColorConversions.ToDouble(value.Red),
            RgbaColorConversions.ToDouble(value.Green),
            RgbaColorConversions.ToDouble(value.Blue),
            RgbaColorConversions.ToDouble(value.Alpha));
    }

    public static Rgba64Float FromRgba16UNorm(Rgba16UNorm value)
    {
        return new Rgba64Float(
            RgbaColorConversions.ToDouble(value.Red),
            RgbaColorConversions.ToDouble(value.Green),
            RgbaColorConversions.ToDouble(value.Blue),
            RgbaColorConversions.ToDouble(value.Alpha));
    }

    public static Rgba64Float FromRgba16SNorm(Rgba16SNorm value)
    {
        return new Rgba64Float(
            RgbaColorConversions.ToDouble(value.Red),
            RgbaColorConversions.ToDouble(value.Green),
            RgbaColorConversions.ToDouble(value.Blue),
            RgbaColorConversions.ToDouble(value.Alpha));
    }

    public static Rgba64Float FromRgba16Float(Rgba16Float value)
    {
        return new Rgba64Float(
            RgbaColorConversions.ToDouble(value.Red),
            RgbaColorConversions.ToDouble(value.Green),
            RgbaColorConversions.ToDouble(value.Blue),
            RgbaColorConversions.ToDouble(value.Alpha));
    }

    public static Rgba64Float FromRgba32Float(Rgba32Float value)
    {
        return new Rgba64Float(value.Red, value.Green, value.Blue, value.Alpha);
    }
}
