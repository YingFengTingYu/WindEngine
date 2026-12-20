#nullable enable annotations
using WindEngine.Assets.Catalog;

namespace WindEngine.Textures;

public sealed record AssetTextureInfo(string Encoding, string Alpha, string ColorSpace, IReadOnlyList<AssetMip> Mips)
{
    private readonly IReadOnlyList<AssetMip> mips = CatalogCollections.Copy(Mips);
    public IReadOnlyList<AssetMip> Mips
    {
        get => mips;
        init => mips = CatalogCollections.Copy(value);
    }
}

public sealed record AssetMip(int Width, int Height, long Offset, int Length, int RowPitch);
