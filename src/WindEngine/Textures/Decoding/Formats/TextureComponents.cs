// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
#nullable enable
namespace WindEngine.Textures.Decoding.Formats;

internal enum TextureComponents
{
    R,
    Rg,
    Rgb,
    Yuv,
    Yuva,
    Rgba,
    Bgr,
    Bgra,
    Bgrx,
    Argb,
    Abgr,
    Alpha,
    Luminance,
    LuminanceAlpha,
    Intensity,
    Depth,
    Stencil,
    DepthStencil
}
