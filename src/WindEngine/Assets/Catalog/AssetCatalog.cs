#nullable enable annotations
using WindEngine.Textures;

namespace WindEngine.Assets.Catalog;

public sealed record AssetCatalog(int Version, string Package, string[] Startup, AssetBundleInfo[] Bundles, AssetRecord[] Resources);
public sealed record AssetBundleInfo(string Name, string Hash, long Length, string[] Dependencies);
public sealed record AssetRecord(string Id, string Group, string Type, int Version, string Bundle, string BlobBundle,
    string Blob, Dictionary<string, string>? Properties, string[] Dependencies, AssetTextureInfo? Texture)
{
    public AssetBlob? Location { get; init; }
}
public sealed record AssetBlob(string Hash, long Offset, int StoredLength, int Length, bool Zstd)
{
    public Dictionary<string, AssetTextureInfo>? Images { get; init; }
    internal string? BundleHash { get; init; }
}
