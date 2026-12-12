namespace WindEngine.Textures.Upload;

// Storage describes the bytes read from the bundle or .tex. Upload describes the bytes passed to the driver.
internal readonly record struct TexturePlan(string CacheEncoding, string StorageEncoding, AssetMip[] StorageLevels,
    int StorageLength, string UploadEncoding, AssetMip[] UploadLevels, int UploadLength, int[] PhysicalOrder, bool Native)
{
    internal int Capacity => Math.Max(StorageLength, UploadLength);
}
internal readonly record struct PreparedTexture(string Encoding, AssetMip[] Levels, ReadOnlyMemory<byte> Data, bool Native);
