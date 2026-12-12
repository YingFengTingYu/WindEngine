// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
#nullable enable
namespace WindEngine.Textures.Decoding.Colors;

internal struct Rgba64UNorm(ulong red, ulong green, ulong blue, ulong alpha = ulong.MaxValue)
    : IPixel<Rgba64UNorm>
{
    public ulong Red = red;
    public ulong Green = green;
    public ulong Blue = blue;
    public ulong Alpha = alpha;

    public static Rgba64UNorm FromRgba8UNorm(Rgba8UNorm value)
    {
        return new Rgba64UNorm(
            RgbaColorConversions.ToUInt64(value.Red),
            RgbaColorConversions.ToUInt64(value.Green),
            RgbaColorConversions.ToUInt64(value.Blue),
            RgbaColorConversions.ToUInt64(value.Alpha));
    }

    public static Rgba64UNorm FromRgba16UNorm(Rgba16UNorm value)
    {
        return new Rgba64UNorm(
            RgbaColorConversions.ToUInt64(value.Red),
            RgbaColorConversions.ToUInt64(value.Green),
            RgbaColorConversions.ToUInt64(value.Blue),
            RgbaColorConversions.ToUInt64(value.Alpha));
    }

    public static Rgba64UNorm FromRgba16SNorm(Rgba16SNorm value)
    {
        return new Rgba64UNorm(
            RgbaColorConversions.ToUInt64(value.Red),
            RgbaColorConversions.ToUInt64(value.Green),
            RgbaColorConversions.ToUInt64(value.Blue),
            RgbaColorConversions.ToUInt64(value.Alpha));
    }

    public static Rgba64UNorm FromRgba16Float(Rgba16Float value)
    {
        return new Rgba64UNorm(
            RgbaColorConversions.ToUInt64(value.Red),
            RgbaColorConversions.ToUInt64(value.Green),
            RgbaColorConversions.ToUInt64(value.Blue),
            RgbaColorConversions.ToUInt64(value.Alpha));
    }

    public static Rgba64UNorm FromRgba32Float(Rgba32Float value)
    {
        return new Rgba64UNorm(
            RgbaColorConversions.ToUInt64(value.Red),
            RgbaColorConversions.ToUInt64(value.Green),
            RgbaColorConversions.ToUInt64(value.Blue),
            RgbaColorConversions.ToUInt64(value.Alpha));
    }
}
