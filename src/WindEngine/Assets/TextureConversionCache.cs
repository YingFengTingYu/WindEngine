using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace WindEngine.Assets;

internal sealed class TextureConversionCache
{
    private const long DiskLimit = 256L << 20;
    private readonly string directory;
    private readonly Lock maintenance = new();
    private long bytesSinceTrim = DiskLimit;
    private const int TrimBatch = 8 << 20;
    internal bool Enabled => directory != null;

    internal TextureConversionCache(string directory) => this.directory = directory;

    internal static string Key(string blob, AssetTextureInfo info, string output, int levels)
    {
        // Include source slices: two views of identical bytes can have different dimensions.
        if (info.Encoding is "etc1s" or "uastc") output = "managed-v2/" + output;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        // Codec fixes can change derived pixels and GPU blocks for the same source blob.
        hash.AppendData("TextureCompressor/0.1.1"u8);
        hash.AppendData(Convert.FromHexString(blob));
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
        return Convert.ToHexStringLower(hash.GetHashAndReset());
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
            // The Web host verifies IndexedDB bytes before pinning them. Other MEMFS entries are our own atomic writes.
            if (OperatingSystem.IsBrowser()) return true;
            Span<byte> stored = stackalloc byte[32], actual = stackalloc byte[32];
            stream.ReadExactly(stored);
            SHA256.HashData(bytes, actual);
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
                SHA256.HashData(bytes, checksum);
                stream.Write(checksum);
            }
            File.Move(temp, Path.Combine(directory, key + ".tex"), true);
            if (OperatingSystem.IsBrowser()) return; // IndexedDB owns the browser quota.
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
