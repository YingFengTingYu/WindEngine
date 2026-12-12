# Runtime texture decoders

This directory contains a decode-only C# subset adapted from
[YingFengTingYu/TextureCompressor at e877929d](https://github.com/YingFengTingYu/TextureCompressor/tree/e877929d16fed467222f91c121f895badf6c3d0e).
It is compiled into WindEngine. There is no run-time TextureCompressor package,
registry, source generator, encoder, or native library. The engine has its own
Basis container/ETC1S handling and UASTC decoder/transcoder outside this directory.

## Runtime boundary

`TextureDecoder.Decode` validates a mip range and its exact encoded layout before
writing tightly packed RGBA8. `DecodePitched` also accepts device row padding.
The block routines work on spans. Only the final store clips the footprint.
`Pixels.Rgba8` is four bytes in channel order. BC6H reconstructs signed or
unsigned half values and ASTC HDR preserves binary16 rounding before clamping.
Color textures keep their stored transfer function and alpha convention.
No catalog name requests an extra sRGB-to-linear conversion.

`Formats.TextureFormatInfo` holds the block geometry and identifies the decoder.
`Layout.TextureLayout` validates mip chains. The public legacy raw formats keep
their numeric IDs and square PVRTC1 storage. Catalog PVRTC1 allows rectangular
power-of-two dimensions. PVRTC2 uses row-major RGBA words.

ETC1S reads color and alpha slices in lockstep, passing each 4×4 block straight
to the ETC1 primitive. PVRTC reads wrapping neighborhoods directly from the
encoded mip. The separate Basis-to-PVRTC1 transcode needs the source blocks and
neighbor endpoints across passes. UASTC reuses Zstd workspace across levels.

## Upload and conversion

* GPU-native textures still upload without CPU decoding when the driver supports them.
* UASTC LDR 4×4 and ETC1S both transcode to ASTC 4×4, BC1/3/4/5/7,
  ETC1 RGB, ETC2 RGBA, EAC R11/RG11, and PVRTC1 4bpp RGB/RGBA.
* ETC1S also transcodes to PVRTC2 4bpp, ATC RGB/interpolated-alpha RGBA,
  and FXT1 RGB. An RGB-only output is never auto-selected for a texture with alpha.
* PVRTC1 requires power-of-two dimensions. Small mip levels retain the format's
  minimum 2×2 blocks. PVRTC1 conversion fits neighboring endpoints directly from Basis blocks.
* BC4/5 and EAC R11/RG11 require explicit selection via `AssetBasisTexture.Transcode`.
  BC5/RG11 use source alpha for the second channel.
  These formats are never automatically chosen for color textures.
* Otherwise the renderer receives RGBA8888 (or BGRA8888 if required by the driver).
  The fallback cache stores RGBA8888. Source textures
  already stored as packed pixels remain supported. The asset format is unchanged.

Keep general encoding tools and codec registration in WindEngine.Pack. Compare
changes against the packer's emitted textures and Basis reference in
`tests/WindEngine.Tests --asset-texture-codecs` and `--basis-transcode-matrix`. Run `tests/RenderEffectBlend` with a BC-capable backend and `--textures` to verify native upload and readback. Bump the salt in
`TextureConversionCache` only when a change can alter derived texture bytes.
