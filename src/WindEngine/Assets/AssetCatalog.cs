using System.Buffers.Binary;

namespace WindEngine.Assets;

public sealed record AssetCatalog(int Version, string Package, string[] Startup, AssetBundleInfo[] Bundles, AssetRecord[] Resources);
public sealed record AssetBundleInfo(string Name, string Hash, long Length, string[] Dependencies);
public sealed record AssetRecord(string Id, string Group, string Type, int Version, string Bundle, string BlobBundle,
    string Blob, Dictionary<string, string> Properties, string[] Dependencies, AssetTextureInfo Texture)
{
    public AssetBlob Location { get; init; }
}
public sealed record AssetTextureInfo(string Encoding, string Alpha, string ColorSpace, AssetMip[] Mips);
public sealed record AssetMip(int Width, int Height, long Offset, int Length, int RowPitch);
public sealed record AssetBlob(string Hash, long Offset, int StoredLength, int Length, bool Zstd)
{
    public Dictionary<string, AssetTextureInfo> Images { get; init; }
    internal string BundleHash { get; init; }
}


public static class AssetBundle
{
    private static ReadOnlySpan<byte> Signature => "WBundle3"u8;
    private const int PrefixLength = 12;
    private const int MaxIndexLength = 64 * 1024 * 1024;

    public static void WriteHeader(Stream stream, AssetBlob[] blobs)
    {
        byte[] index = AssetMetadata.WriteBlobs(blobs);
        if (index.Length > MaxIndexLength) throw new InvalidDataException("Bundle index too large.");
        Span<byte> prefix = stackalloc byte[PrefixLength];
        Signature.CopyTo(prefix);
        BinaryPrimitives.WriteInt32LittleEndian(prefix[8..], index.Length);
        stream.Write(prefix);
        stream.Write(index);
    }

    internal static Dictionary<string, AssetBlob> ReadIndex(Stream stream, string bundleHash = null)
    {
        Span<byte> prefix = stackalloc byte[PrefixLength];
        stream.ReadExactly(prefix);
        if (!prefix[..8].SequenceEqual(Signature)) throw new InvalidDataException("Invalid Wind bundle.");
        int length = BinaryPrimitives.ReadInt32LittleEndian(prefix[8..]);
        if (length < 2 || length > MaxIndexLength || length > stream.Length - PrefixLength) throw new InvalidDataException("Invalid bundle index length.");
        byte[] index = GC.AllocateUninitializedArray<byte>(length);
        stream.ReadExactly(index);
        var blobs = AssetMetadata.ReadBlobs(index);
        var result = new Dictionary<string, AssetBlob>(blobs.Length, StringComparer.Ordinal);
        long dataStart = stream.Position, next = 0;
        foreach (var blob in blobs)
        {
            ContentArchive.ValidateHash(blob.Hash);
            if (blob.Offset != next || blob.Length < 0 || (!blob.Zstd && blob.StoredLength != blob.Length))
                throw new InvalidDataException("Invalid bundle entry.");
            AssetReadStream.ValidateRange(blob.Offset, blob.StoredLength, stream.Length - dataStart);
            result.Add(blob.Hash, blob with { Offset = dataStart + blob.Offset, BundleHash = bundleHash });
            next += blob.StoredLength;
        }
        if (next != stream.Length - dataStart) throw new InvalidDataException("Unexpected bundle length.");
        return result;
    }
}
