# Runtime texture decoders

This directory contains a decode-only C# subset adapted from
[YingFengTingYu/TextureCompressor at e877929d](https://github.com/YingFengTingYu/TextureCompressor/tree/e877929d16fed467222f91c121f895badf6c3d0e).
It is compiled into WindEngine. There is no run-time TextureCompressor package,
registry, source generator, encoder, or native library. The engine has its own
Basis container/ETC1S handling and UASTC decoder/transcoder outside this directory.

* GPU-native textures still upload without CPU decoding when the driver supports them.
* UASTC LDR 4×4 and ETC1S both transcode to ASTC 4×4, BC1/3/4/5/7,
  ETC1 RGB, ETC2 RGBA, EAC R11/RG11, and PVRTC1 4bpp RGB/RGBA.
* ETC1S also transcodes to PVRTC2 4bpp RGB/RGBA, ATC RGB/interpolated-alpha RGBA,
  and FXT1 RGB. An RGB-only output is never auto-selected for a texture with alpha.
* PVRTC1 requires power-of-two dimensions; small mip levels retain the format's
  minimum 2×2 blocks. PVRTC1 conversion fits neighboring endpoints directly from Basis blocks,
  not a decoded RGBA image.
* BC4/5 and EAC R11/RG11 require explicit selection via `AssetBasisTexture.Transcode`;
  the second channel of BC5/RG11 comes from source alpha, not source green.
  These formats are never automatically chosen for color textures.
* Otherwise the renderer receives RGBA8888 (or BGRA8888 if required by the driver).
  The conversion cache stores RGBA8888, not quantized RGBA4444. Source textures
  already stored as packed pixels remain supported; the asset format is unchanged.

Keep general encoding tools and codec registration in WindEngine.Pack. Compare
changes against the packer's emitted textures and Basis reference in
`tests/WindEngine.Tests --asset-texture-codecs` and `--basis-transcode-matrix`. Bump the salt in
`TextureConversionCache` only when a change can alter derived texture bytes.
