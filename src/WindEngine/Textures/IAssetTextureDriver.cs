#nullable enable annotations
using WindEngine.Graphics.Imaging;
namespace WindEngine.Textures;

public interface IAssetTextureDriver
{
    /// <summary>True when CreateAssetTexture consumes or copies the input before returning.
    /// Drivers that retain the read-only memory receive an independently owned buffer.</summary>
    bool ConsumesUploadBeforeReturn => false;
    int MaxAssetTextureWidth => 4096;
    int MaxAssetTextureHeight => 4096;
    // Immutable textures may have GPU encodings that cannot be read or edited as RGBA.
    bool NeedsAssetPixelSource(string encoding) => encoding is not ("rgba8888" or "bgra8888");
    /// <summary>Tests the exact input layout. Packed 4444 and 565 names list components from the high to low bits of a little-endian word.</summary>
    bool SupportsAssetTexture(string encoding, IReadOnlyList<AssetMip> mips);
    DeviceImage CreateAssetTexture(string encoding, IReadOnlyList<AssetMip> mips, ReadOnlyMemory<byte> data);
}

// Optional layout restriction. The driver still checks the exact prefix before upload.
internal interface IAssetTextureMipLimit
{
    int GetMipLimit(string encoding, IReadOnlyList<AssetMip> mips);
}
