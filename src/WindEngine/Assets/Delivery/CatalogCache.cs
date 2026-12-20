#nullable enable
using WindEngine.Assets.Catalog;
using WindEngine.Assets.Storage;

namespace WindEngine.Assets.Delivery;

/// <summary>The private cache stores a digest and the exact source document in one atomic file.
/// A legacy WindCat4 file has no digest and must still pass the normal catalog validation.</summary>
internal static class CatalogCache
{
    internal static async Task<byte[]> ReadAsync(Stream input, bool synchronous, CancellationToken token, string? expectedHash = null)
    {
        long length = input.Length;
        if (length < 1 || length > AssetMetadata.MaxBytes + AssetMetadata.CacheHeaderSize)
            throw new InvalidDataException("Invalid asset catalog size.");
        var bytes = new byte[(int)length];
        int offset = 0;
        while (offset < bytes.Length)
        {
            token.ThrowIfCancellationRequested();
            int count = synchronous ? input.Read(bytes, offset, bytes.Length - offset)
                : await input.ReadAsync(bytes, offset, bytes.Length - offset, token).ConfigureAwait(false);
            if (count == 0) throw new InvalidDataException("Truncated asset catalog.");
            offset += count;
        }
        if (expectedHash != null && AssetMetadata.FormatHash(BclCompat.HashData(bytes)) != expectedHash)
            throw new InvalidDataException("Installed catalog checksum failed.");
        int start = AssetMetadata.CatalogOffset(bytes);
        return start == 0 ? bytes : bytes.AsSpan(start).ToArray();
    }

    internal static async Task<byte[]> DownloadAsync(HttpClient client, Uri uri, CancellationToken token)
    {
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
#if !ILBACKPORT
        // The phone HTTP shim only exposes a stream. Enforce the limit while reading on all targets.
        if (response.Content.Headers.ContentLength > AssetMetadata.MaxBytes)
            throw new InvalidDataException("Asset catalog exceeds the size limit.");
#endif
        using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var output = new MemoryStream();
        byte[] buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(65536);
        try
        {
            int n;
            while ((n = await source.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
            {
                if (n > AssetMetadata.MaxBytes - output.Length)
                    throw new InvalidDataException("Asset catalog exceeds the size limit.");
                output.Write(buffer, 0, n);
            }
            return output.ToArray();
        }
        finally { System.Buffers.ArrayPool<byte>.Shared.Return(buffer); }
    }

    internal static async Task PublishAsync(string path, byte[] catalog, CancellationToken token)
    {
        string directory = Path.GetDirectoryName(path)!;
        string temp = Path.Combine(directory, "wind-catalog-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
            {
                output.Write(AssetMetadata.CacheSignature);
                output.Write(BclCompat.HashData(catalog));
                await output.WriteAsync(catalog, 0, catalog.Length, token).ConfigureAwait(false);
                output.Flush(true);
            }
            token.ThrowIfCancellationRequested();
            if (File.Exists(path))
                File.Copy(path, Path.Combine(directory, "wind-catalog-" + Guid.NewGuid().ToString("N") + ".retired"));
            BclCompat.MoveFile(temp, path, true);
        }
        finally { File.Delete(temp); }
    }
}
