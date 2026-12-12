// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
#nullable enable
namespace WindEngine.Textures.Decoding.Colors;

internal struct Rgba16UNorm(ushort red, ushort green, ushort blue, ushort alpha = ushort.MaxValue)
    : IPixel<Rgba16UNorm>
{
    public ushort Red = red;
    public ushort Green = green;
    public ushort Blue = blue;
    public ushort Alpha = alpha;

    public static Rgba16UNorm FromRgba8UNorm(Rgba8UNorm value)
    {
        return new Rgba16UNorm(
            RgbaColorConversions.ToUNorm16(value.Red),
            RgbaColorConversions.ToUNorm16(value.Green),
            RgbaColorConversions.ToUNorm16(value.Blue),
            RgbaColorConversions.ToUNorm16(value.Alpha));
    }

    public static Rgba16UNorm FromRgba16UNorm(Rgba16UNorm value)
    {
        return value;
    }

    public static Rgba16UNorm FromRgba16SNorm(Rgba16SNorm value)
    {
        return new Rgba16UNorm(
            RgbaColorConversions.ToUNorm16(value.Red),
            RgbaColorConversions.ToUNorm16(value.Green),
            RgbaColorConversions.ToUNorm16(value.Blue),
            RgbaColorConversions.ToUNorm16(value.Alpha));
    }

    public static Rgba16UNorm FromRgba16Float(Rgba16Float value)
    {
        return new Rgba16UNorm(
            RgbaColorConversions.ToUNorm16(value.Red),
            RgbaColorConversions.ToUNorm16(value.Green),
            RgbaColorConversions.ToUNorm16(value.Blue),
            RgbaColorConversions.ToUNorm16(value.Alpha));
    }

    public static Rgba16UNorm FromRgba32Float(Rgba32Float value)
    {
        return new Rgba16UNorm(
            RgbaColorConversions.FloatToUNorm16(value.Red),
            RgbaColorConversions.FloatToUNorm16(value.Green),
            RgbaColorConversions.FloatToUNorm16(value.Blue),
            RgbaColorConversions.FloatToUNorm16(value.Alpha));
    }
}
