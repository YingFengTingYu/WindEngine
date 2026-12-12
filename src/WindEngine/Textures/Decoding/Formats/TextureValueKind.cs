// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
#nullable enable
namespace WindEngine.Textures.Decoding.Formats;

internal enum TextureValueKind
{
    UNorm,
    SNorm,
    UInt,
    SInt,
    Float,
    Srgb,
    XR,
    XRSrgb,
    DepthStencil
}
