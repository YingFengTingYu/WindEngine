#nullable enable annotations
namespace WindEngine.Textures;

public sealed record AssetTextureInfo(string Encoding, string Alpha, string ColorSpace, AssetMip[] Mips);
public sealed record AssetMip(int Width, int Height, long Offset, int Length, int RowPitch);
