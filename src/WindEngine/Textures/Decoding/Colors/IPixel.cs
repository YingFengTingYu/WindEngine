// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
#nullable enable
namespace WindEngine.Textures.Decoding.Colors;

internal interface IPixel<TSelf>
    where TSelf : unmanaged, IPixel<TSelf>
{

    static abstract TSelf FromRgba8UNorm(Rgba8UNorm value);

    static virtual TSelf FromRgba16UNorm(Rgba16UNorm value) =>
        TSelf.FromRgba8UNorm(Rgba8UNorm.FromRgba16UNorm(value));

    static virtual TSelf FromRgba16SNorm(Rgba16SNorm value) =>
        TSelf.FromRgba8UNorm(Rgba8UNorm.FromRgba16SNorm(value));

    static virtual TSelf FromRgba16Float(Rgba16Float value) =>
        TSelf.FromRgba8UNorm(Rgba8UNorm.FromRgba16Float(value));

    static virtual TSelf FromRgba32Float(Rgba32Float value) =>
        TSelf.FromRgba8UNorm(Rgba8UNorm.FromRgba32Float(value));
}
