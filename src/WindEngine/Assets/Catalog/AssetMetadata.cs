#nullable enable annotations
using System.Buffers.Binary;
using System.Text;
using WindEngine.Resources;
using WindEngine.Textures;
using WindEngine.Textures.Layout;

namespace WindEngine.Assets.Catalog;

// All integers are little endian. A negative string token introduces ~token UTF-8 bytes,
// a nonnegative token refers to an earlier string in the same document.
public static class AssetMetadata
{
    internal const int MaxBytes = 64 * 1024 * 1024;
    internal const int CacheHeaderSize = 8 + 32;
    internal static ReadOnlySpan<byte> CacheSignature => "WindCch1"u8;

    internal static int CatalogOffset(ReadOnlySpan<byte> bytes)
    {
        if (!bytes.StartsWith(CacheSignature))
        {
            if (bytes.Length > MaxBytes) throw new InvalidDataException("Invalid asset catalog size.");
            return 0;
        }
        if (bytes.Length <= CacheHeaderSize || !bytes[8..CacheHeaderSize].SequenceEqual(BclCompat.HashData(bytes[CacheHeaderSize..])))
            throw new InvalidDataException("Cached catalog checksum failed.");
        return CacheHeaderSize;
    }

    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static string FormatHash(ReadOnlySpan<byte> digest)
    {
#if NET9_0_OR_GREATER
        return Convert.ToHexStringLower(digest);
#else
        return BclCompat.ToHexString(digest).ToLowerInvariant();
#endif
    }

    internal static void ValidateHash(string hash)
    {
        if (hash == null || hash.Length != 64 || hash.Any(c => !BclCompat.IsAsciiDigit(c) && c is not (>= 'a' and <= 'f')))
            throw new InvalidDataException("Expected a lowercase SHA-256 digest.");
    }

    private sealed class Writer : BinaryWriter
    {
        private readonly Dictionary<string, int> strings = new(StringComparer.Ordinal);
        internal Writer() : base(new MemoryStream(), Utf8) { }
        internal byte[] Finish()
        {
            if (BaseStream.Length > MaxBytes) throw new InvalidDataException("Asset metadata too large.");
            return ((MemoryStream)BaseStream).ToArray();
        }
        internal void Text(string value)
        {
            if (strings.TryGetValue(value, out int id)) { Write(id); return; }
            strings.Add(value, strings.Count);
            byte[] bytes = Utf8.GetBytes(value);
            Write(~bytes.Length);
            Write(bytes);
        }
        internal void Names(IReadOnlyList<string> names)
        {
            Write(names.Count);
            foreach (string name in names) Text(name);
        }
        internal void Hash(string hash) => Write(BclCompat.FromHexString(hash));
        internal void Texture(AssetTextureInfo info)
        {
            Write(info != null);
            if (info == null) return;
            Text(info.Encoding); Text(info.Alpha); Text(info.ColorSpace);
            Write(info.Mips.Count);
            foreach (var m in info.Mips)
            {
                Write(m.Width); Write(m.Height); Write(m.Offset); Write(m.Length); Write(m.RowPitch);
            }
        }
    }

    private ref struct Reader(ReadOnlySpan<byte> data)
    {
        private ReadOnlySpan<byte> rest = data;
        private readonly List<string> strings = new();
        internal ReadOnlySpan<byte> Take(int length)
        {
            if ((uint)length > (uint)rest.Length) throw new InvalidDataException("Truncated asset metadata.");
            var value = rest[..length]; rest = rest[length..]; return value;
        }
        internal void End() { if (!rest.IsEmpty) throw new InvalidDataException("Unexpected trailing asset metadata."); }
        internal int Int() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
        internal long Long() => BinaryPrimitives.ReadInt64LittleEndian(Take(8));
        internal bool Flag() => BclCompat.ReadAt(Take(1),0) switch { 0 => false, 1 => true, _ => throw new InvalidDataException("Invalid flag.") };
        internal int Count(int minimum)
        {
            int n = Int();
            if ((uint)n > (uint)Math.Min(1_000_000, rest.Length / minimum)) throw new InvalidDataException("Invalid asset metadata count.");
            return n;
        }
        internal string Text()
        {
            int token = Int();
            if (token >= 0) return token < strings.Count ? strings[token] : throw new InvalidDataException("Invalid string reference.");
            string value = Utf8.GetString(Take(~token));
            strings.Add(value); return value;
        }
        internal string[] Names()
        {
            int count = Count(4);
            if (count == 0) return [];
            var names = new string[count];
            for (int i = 0; i < names.Length; i++) names[i] = Text();
            return names;
        }
        internal string Hash() => FormatHash(Take(32));
        internal AssetTextureInfo Texture()
        {
            if (!Flag()) return null;
            string encoding = Text(), alpha = Text(), color = Text();
            int count = Count(24);
            if (count is < 1 or > TextureLayout.MaxLevels) throw new InvalidDataException("Invalid mip count.");
            var mips = new AssetMip[count];
            for (int i = 0; i < count; i++) mips[i] = new(Int(), Int(), Long(), Int(), Int());
            return new(encoding, alpha, color, mips);
        }
    }

    public static byte[] WriteCatalog(AssetCatalog catalog)
    {
        using var w = new Writer();
        w.Write("WindCat5"u8); w.Write(catalog.Version); w.Text(catalog.Package); w.Names(catalog.Startup);
        w.Write(catalog.Bundles.Count);
        foreach (var b in catalog.Bundles) { w.Text(b.Name); w.Hash(b.Hash); w.Write(b.Length); w.Names(b.Dependencies); }
        w.Write(catalog.Resources.Count);
        foreach (var asset in catalog.Resources)
        {
            w.Text(asset.Id); w.Text(asset.Group); w.Text(asset.Type); w.Write(asset.Version);
            w.Write(asset.Variants.Count);
            foreach (var source in asset.Variants)
            {
                var key = source.Variant;
                w.Text(key.Locale ?? ""); w.Write(key.Scale); w.Text(key.Quality ?? "");
                w.Text(source.Bundle); w.Names(source.Dependencies); w.Text(source.BlobBundle); w.Hash(source.Blob);
                w.Write(source.Properties?.Count ?? 0);
                if (source.Properties != null)
                    foreach (var p in source.Properties.OrderBy(p => p.Key, StringComparer.Ordinal)) { w.Text(p.Key); w.Text(p.Value); }
                w.Texture(source.Texture);
                w.Write(source.Location != null);
                if (source.Location is {} location)
                {
                    w.Write(location.Offset); w.Write(location.StoredLength); w.Write(location.Length); w.Write(location.Zstd);
                }
            }
        }
        return w.Finish();
    }

    public static AssetCatalog ReadCatalog(Stream input)
    {
        long length = input.Length - input.Position;
        if (length < 1 || length > MaxBytes + CacheHeaderSize) throw new InvalidDataException("Invalid catalog size.");
        byte[] bytes = System.Buffers.ArrayPool<byte>.Shared.Rent((int)length);
        try
        {
            var data = bytes.AsSpan(0, (int)length);
            input.ReadExactly(data);
            data = data[CatalogOffset(data)..];
            bool typed = data.StartsWith("WindCat5"u8);
            if (!typed && !data.StartsWith("WindCat4"u8)) throw new InvalidDataException("Invalid asset catalog signature.");
            var r = new Reader(data[8..]);
            int version = r.Int(); string package = r.Text(); var startup = r.Names();
            var bundles = new AssetBundleInfo[r.Count(48)];
            for (int i = 0; i < bundles.Length; i++) bundles[i] = new(r.Text(), r.Hash(), r.Long(), r.Names());
            var resources = new AssetRecord[r.Count(typed ? 72 : 12)];
            var legacy = new (string Id, string Bundle, string[] Dependencies)[typed ? 0 : resources.Length];
            for (int i = 0; i < legacy.Length; i++) legacy[i] = (r.Text(), r.Text(), r.Names());
            for (int i = 0; i < resources.Length; i++)
            {
                string id = typed ? r.Text() : legacy[i].Id;
                string group = r.Text(), type = r.Text();
                int v = r.Int();
                var sources = new AssetVariant[typed ? r.Count(62) : 1];
                for (int j = 0; j < sources.Length; j++)
                {
                    var key = ResourceVariant.Default;
                    if (typed)
                    {
                        string locale = r.Text();
                        float scale = BclCompat.ReadSingleLittleEndian(r.Take(4));
                        string quality = r.Text();
                        if (locale.Length != 0 || scale != 1 || quality.Length != 0)
                            key = new ResourceVariant(locale.Length == 0 ? null : locale, scale, quality.Length == 0 ? null : quality);
                    }
                    string bundle = typed ? r.Text() : legacy[i].Bundle;
                    var dependencies = typed ? r.Names() : legacy[i].Dependencies;
                    string owner = r.Text(), blob = r.Hash();
                    int n = r.Count(8);
                    var props = n == 0 ? null : new Dictionary<string, string>(n, StringComparer.Ordinal);
                    for (int k = 0; k < n; k++) props.Add(r.Text(), r.Text());
                    var texture = r.Texture();
                    var location = r.Flag() ? new AssetBlob(blob, r.Long(), r.Int(), r.Int(), r.Flag()) : null;
                    sources[j] = new(key, bundle, owner, blob, props, dependencies, texture) { Location = location };
                }
                resources[i] = new(id, group, type, v, sources);
            }
            r.End();
            return new(version, package, startup, bundles, resources);
        }
        finally { System.Buffers.ArrayPool<byte>.Shared.Return(bytes); }
    }

    internal static byte[] WriteBlobs(AssetBlob[] blobs)
    {
        using var w = new Writer();
        w.Write(blobs.Length);
        foreach (var b in blobs)
        {
            w.Hash(b.Hash); w.Write(b.Offset); w.Write(b.StoredLength); w.Write(b.Length); w.Write(b.Zstd);
            w.Write(b.Images?.Count ?? 0);
            if (b.Images != null) foreach (var p in b.Images.OrderBy(p => p.Key, StringComparer.Ordinal)) { w.Text(p.Key); w.Texture(p.Value); }
        }
        return w.Finish();
    }

    internal static AssetBlob[] ReadBlobs(ReadOnlySpan<byte> data)
    {
        var r = new Reader(data);
        var blobs = new AssetBlob[r.Count(53)];
        for (int i = 0; i < blobs.Length; i++)
        {
            string hash = r.Hash(); long offset = r.Long(); int stored = r.Int(), length = r.Int(); bool zstd = r.Flag();
            int count = r.Count(5);
            var images = count == 0 ? null : new Dictionary<string, AssetTextureInfo>(count, StringComparer.Ordinal);
            for (int j = 0; j < count; j++) images.Add(r.Text(), r.Texture() ?? throw new InvalidDataException("Missing texture layout."));
            blobs[i] = new(hash, offset, stored, length, zstd) { Images = images };
        }
        r.End(); return blobs;
    }

    internal static byte[] WriteDirectory(Dictionary<string, ContentEntry> entries)
    {
        using var w = new Writer();
        w.Write("WindDir2"u8); w.Write(entries.Count);
        foreach (var p in entries) { w.Text(p.Key); w.Write(p.Value.Offset); w.Write(p.Value.Length); w.Hash(p.Value.Hash); }
        return w.Finish();
    }

    internal static Dictionary<string, ContentEntry> ReadDirectory(ReadOnlySpan<byte> data)
    {
        if (!data.StartsWith("WindDir2"u8))
            throw new InvalidDataException("Invalid content directory signature.");
        var r = new Reader(data[8..]); int count = r.Count(52);
        var entries = new Dictionary<string, ContentEntry>(count, StringComparer.Ordinal);
        for (int i = 0; i < count; i++) entries.Add(r.Text(), new(r.Long(), r.Long(), r.Hash()));
        r.End(); return entries;
    }

    public static byte[] WriteTiles(TiledImageLayout layout)
    {
        using var w = new Writer();
        w.Write("WindTil2"u8); w.Write(layout.Width); w.Write(layout.Height); w.Write(layout.Tiles.Length);
        foreach (var t in layout.Tiles)
        { w.Text(t.Image); w.Write(t.X); w.Write(t.Y); w.Write(t.Width); w.Write(t.Height); w.Write(t.SourceX); w.Write(t.SourceY); }
        return w.Finish();
    }

    internal static TiledImageLayout ReadTiles(ReadOnlySpan<byte> data)
    {
        if (!data.StartsWith("WindTil2"u8)) throw new InvalidDataException("Invalid tiled image signature.");
        var r = new Reader(data[8..]); int width = r.Int(), height = r.Int();
        var tiles = new AssetTile[r.Count(28)];
        for (int i = 0; i < tiles.Length; i++) tiles[i] = new(r.Text(), r.Int(), r.Int(), r.Int(), r.Int(), r.Int(), r.Int());
        r.End(); return new(width, height, tiles);
    }
}

internal sealed record ContentEntry(long Offset, long Length, string Hash);
