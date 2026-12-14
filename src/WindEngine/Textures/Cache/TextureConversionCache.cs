using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using WindEngine.Assets.Catalog;

namespace WindEngine.Textures.Cache;

internal class TextureConversionCache(string directory, bool verifyReads = true, bool trimFiles = true)
{
    private const long DiskLimit = 256L << 20;
    private readonly SystemLock maintenance = new();
    private long bytesSinceTrim = DiskLimit;
    private const int TrimBatch = 8 << 20;
    internal static string DirectoryFor(string cacheRoot) =>
        cacheRoot == null ? null : Path.Combine(cacheRoot, "textures", "v1");

    internal string GetKey(string blobHash, string bundleHash, AssetTextureInfo info, string output, int levels) =>
        directory == null ? null : FormatKey(Key(blobHash, info, output, levels), bundleHash);

    protected virtual string FormatKey(string key, string bundleHash) => key;

    internal static string Key(string blob, AssetTextureInfo info, string output, int levels)
    {
        // Include source slices: two views of identical bytes can have different dimensions.
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        // Codec fixes can change derived pixels and GPU blocks for the same source blob.
        hash.AppendData("WindEngine/texture-decoder-v1"u8);
        hash.AppendData(BclCompat.FromHexString(blob));
        hash.AppendData(Encoding.UTF8.GetBytes(string.Join('\0', info.Encoding, info.Alpha, info.ColorSpace, output)));
        Span<byte> fields = stackalloc byte[24];
        BinaryPrimitives.WriteInt32LittleEndian(fields, levels);
        hash.AppendData(fields[..4]);
        foreach (var m in info.Mips)
        {
            BinaryPrimitives.WriteInt32LittleEndian(fields, m.Width);
            BinaryPrimitives.WriteInt32LittleEndian(fields[4..], m.Height);
            BinaryPrimitives.WriteInt64LittleEndian(fields[8..], m.Offset);
            BinaryPrimitives.WriteInt32LittleEndian(fields[16..], m.Length);
            BinaryPrimitives.WriteInt32LittleEndian(fields[20..], m.RowPitch);
            hash.AppendData(fields);
        }
        return AssetMetadata.FormatHash(hash.GetHashAndReset());
    }

    internal bool TryRead(string key, Span<byte> bytes)
    {
        if (key == null) return false;
        string path = Path.Combine(directory, key + ".tex");
        if (!File.Exists(path)) return false;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, bufferSize: 1);
            if (stream.Length != bytes.Length + 32L) return false;
            stream.ReadExactly(bytes);
            if (!verifyReads) return true;
            Span<byte> stored = stackalloc byte[32], actual = stackalloc byte[32];
            stream.ReadExactly(stored);
            BclCompat.HashData(bytes, actual);
            return stored.SequenceEqual(actual);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    internal void Put(string key, ReadOnlySpan<byte> bytes)
    {
        if (key == null) return;
        string temp = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            Directory.CreateDirectory(directory);
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 1))
            {
                stream.Write(bytes);
                Span<byte> checksum = stackalloc byte[32];
                BclCompat.HashData(bytes, checksum);
                stream.Write(checksum);
            }
            Publish(temp, Path.Combine(directory, key + ".tex"));
            if (!trimFiles) return;
            lock (maintenance)
            {
                bytesSinceTrim += bytes.Length + 32;
                if (bytesSinceTrim < TrimBatch) return;
                bytesSinceTrim = 0;
                Trim();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void Publish(string temp, string destination)
    {
        // Windows can briefly deny replacement while another reader closes its handle.
        // Keep the old entry intact until the atomic rename succeeds.
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                BclCompat.MoveFile(temp, destination, overwrite: true);
                return;
            }
            catch (Exception error) when (BclCompat.IsWindows() && attempt < 3 &&
                error.HResult is unchecked((int)0x80070005) or unchecked((int)0x80070020))
            {
                Thread.Sleep(1 << attempt);
            }
        }
    }

    private void Trim()
    {
        long size = 0;
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.tex").OrderByDescending(f => f.LastWriteTimeUtc))
        {
            size += file.Length;
            if (size > DiskLimit - TrimBatch) file.Delete();
        }
    }
}
