using WindEngine.Graphics.Rendering;
using System.Buffers.Binary;
using System.Security.Cryptography;
using WindEngine.Resources;

namespace WindEngine.Assets;

/// <summary>A snapshot of one committed directory in a portable content file.</summary>
public sealed class ContentArchive : IAssetStorage, IDisposable
{
    public bool WorkerSafe => true;
    private static ReadOnlySpan<byte> Header => "WindCnt1"u8;
    private static ReadOnlySpan<byte> EndMarker => "WCmtEnd1"u8;
    private const int FooterSize = 56;
    private const int MaxDirectorySize = 64 * 1024 * 1024;
    private readonly FileStream source;
    private readonly Dictionary<string, ContentEntry> entries;
    private readonly Lock gate = new();
    private int references = 1;
    private bool closed;
    public IEnumerable<string> Names => entries.Keys;

    /// <summary>Reads only effects, including those in optional bundles present in this archive.</summary>
    public IEnumerable<(string Catalog, string Bundle, ResourceId Resource, WindFxDocument Effect)> ReadEffects()
    {
        foreach (var name in Names.Where(n => n.EndsWith(".catalog", StringComparison.OrdinalIgnoreCase)))
        {
            using var stream = OpenRead(name);
            var catalog = AssetMetadata.ReadCatalog(stream);
            if (!catalog.Resources.Any(r => r.Type == "wind.effect")) continue;
            using var package = new AssetPackage(catalog.Package, name, this);
            foreach (var descriptor in package.Descriptors.Where(r => r.Type == "wind.effect"))
            {
                var bundle = package.GetBundle(descriptor.Id.Name);
                if (!entries.ContainsKey(package.GetBlobBundleFile(descriptor.Id.Name))) continue;
                using var payload = package.Acquire(descriptor);
                yield return (name, bundle, descriptor.Id, WindFxDocument.Read(payload.Bytes));
            }
        }
    }

    public ContentArchive(string path)
    {
        source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        try { entries = ReadDirectory(source); }
        catch { source.Dispose(); throw; }
    }

    public Stream OpenRead(string name)
    {
        LooseAssetStorage.ValidateName(name);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            if (!entries.TryGetValue(name, out var entry)) throw new FileNotFoundException("Content entry not found.", name);
            var view = new AssetReadStream(source.SafeFileHandle, entry.Offset, entry.Length, Release);
            references++;
            return view;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (closed) return;
            closed = true;
            Release();
        }
    }

    private void Release()
    {
        lock (gate) { if (--references == 0) source.Dispose(); }
    }

    /// <summary>Commits a complete inventory. Unchanged content is referenced at its old offset.
    /// Supplied hashes describe the expected bytes. The last valid directory survives failed writes.</summary>
    public static void Publish(string path, IReadOnlyDictionary<string, string> hashes, IAssetStorage incoming)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        using var output = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
        Dictionary<string, ContentEntry> previous;
        if (output.Length == 0)
        {
            output.Write(Header);
            previous = new(StringComparer.Ordinal);
        }
        else previous = ReadDirectory(output, allowUncommitted: true);

        var updated = new Dictionary<string, ContentEntry>(StringComparer.Ordinal);
        output.Position = output.Length;
        byte[] buffer = new byte[128 * 1024];
        foreach (var (name, expected) in hashes.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            LooseAssetStorage.ValidateName(name);
            ValidateHash(expected);
            if (previous.TryGetValue(name, out var old) && old.Hash == expected) { updated.Add(name, old); continue; }
            using var input = incoming.OpenRead(name);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long offset = output.Position;
            int n;
            while ((n = input.Read(buffer)) != 0)
            {
                hash.AppendData(buffer, 0, n);
                output.Write(buffer, 0, n);
            }
            if (Convert.ToHexStringLower(hash.GetHashAndReset()) != expected)
                throw new InvalidDataException($"Content checksum mismatch for {name}.");
            updated.Add(name, new ContentEntry(offset, output.Position - offset, expected));
        }
        if (previous.Count != 0 && previous.Count == updated.Count && previous.All(p => updated.GetValueOrDefault(p.Key) == p.Value)) return;
        byte[] index = AssetMetadata.WriteDirectory(updated);
        if (index.Length > MaxDirectorySize) throw new InvalidDataException("Content directory too large.");
        Span<byte> footer = stackalloc byte[FooterSize];
        BinaryPrimitives.WriteInt64LittleEndian(footer, output.Position);
        BinaryPrimitives.WriteInt64LittleEndian(footer[8..], index.Length);
        SHA256.HashData(index, footer[16..48]);
        EndMarker.CopyTo(footer[48..]);
        output.Write(index);
        output.Flush(flushToDisk: true);
        output.Write(footer);
        output.Flush(flushToDisk: true);
    }

    internal static void ValidateHash(string hash)
    {
        if (hash == null || hash.Length != 64 || hash.Any(c => !char.IsAsciiDigit(c) && c is not (>= 'a' and <= 'f')))
            throw new InvalidDataException("Expected a lowercase SHA-256 digest.");
    }

    private static Dictionary<string, ContentEntry> ReadDirectory(FileStream stream, bool allowUncommitted = false)
    {
        Span<byte> header = stackalloc byte[8];
        stream.Position = 0;
        stream.ReadExactly(header);
        if (!header.SequenceEqual(Header)) throw new InvalidDataException("Unknown content container.");
        long end = stream.Length;
        byte[] window = new byte[64 * 1024];
        // Usually the first probe succeeds. A partial append may extend well past the previous commit.
        while (end >= Header.Length + FooterSize)
        {
            long start = Math.Max(Header.Length, end - window.Length);
            int count = checked((int)(end - start));
            stream.Position = start;
            stream.ReadExactly(window.AsSpan(0, count));
            while (count >= EndMarker.Length)
            {
                int marker = window.AsSpan(0, count).LastIndexOf(EndMarker);
                if (marker < 0) break;
                var index = TryReadDirectory(stream, start + marker + EndMarker.Length - FooterSize);
                if (index != null) return index;
                count = marker;
            }
            if (start == Header.Length) break;
            end = start + EndMarker.Length - 1;
        }
        if (allowUncommitted) return new(StringComparer.Ordinal);
        throw new InvalidDataException("No committed content directory.");
    }

    private static Dictionary<string, ContentEntry> TryReadDirectory(FileStream stream, long footerOffset)
    {
        if (footerOffset < Header.Length) return null;
        Span<byte> footer = stackalloc byte[FooterSize];
        stream.Position = footerOffset;
        stream.ReadExactly(footer);
        long offset = BinaryPrimitives.ReadInt64LittleEndian(footer);
        long length = BinaryPrimitives.ReadInt64LittleEndian(footer[8..]);
        if (offset < Header.Length || length < 2 || length > MaxDirectorySize || offset != footerOffset - length) return null;
        byte[] bytes = new byte[(int)length];
        stream.Position = offset;
        stream.ReadExactly(bytes);
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(bytes, digest);
        if (!digest.SequenceEqual(footer[16..48])) return null;
        var entries = AssetMetadata.ReadDirectory(bytes);
        foreach ((string name, ContentEntry entry) in entries)
        {
            LooseAssetStorage.ValidateName(name);
            ValidateHash(entry.Hash);
            if (entry.Offset < Header.Length) throw new InvalidDataException();
            AssetReadStream.ValidateRange(entry.Offset, entry.Length, offset);
        }
        return entries;
    }
}

internal sealed record ContentEntry(long Offset, long Length, string Hash);
