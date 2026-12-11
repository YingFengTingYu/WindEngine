# Runtime texture decoders

This directory contains a decode-only C# subset adapted from
[YingFengTingYu/TextureCompressor at e877929d](https://github.com/YingFengTingYu/TextureCompressor/tree/e877929d16fed467222f91c121f895badf6c3d0e).
It is compiled into WindEngine. There is no run-time TextureCompressor package,
registry, source generator, encoder, or native library. The engine has its own
Basis container/ETC1S handling and UASTC decoder/transcoder outside this directory.

* GPU-native textures still upload without CPU decoding when the driver supports them.
* UASTC can go directly to ASTC 4×4, BC7, ETC2 RGBA or BC3.
* ETC1S can go directly to ETC1 for opaque textures or ETC2 RGBA.
* Otherwise the renderer receives RGBA8888 (or BGRA8888 if required by the driver).
  The conversion cache stores RGBA8888, not quantized RGBA4444. Source textures
  already stored as packed pixels remain supported; the asset format is unchanged.

Keep general encoding tools and codec registration in WindEngine.Pack. Compare
changes against the packer's emitted textures and Basis reference in
`tests/WindEngine.Tests --asset-texture-codecs`. Bump the salt in
`TextureConversionCache` only when a change can alter derived texture bytes.
