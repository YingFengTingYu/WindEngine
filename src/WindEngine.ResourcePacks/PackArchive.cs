using System.Security.Cryptography;
using System.Text;
using WindEngine.Assets;
using WindEngine.Assets.Catalog;
using WindEngine.Assets.Storage;
using WindEngine.Resources;
using WindEngine.Textures.Layout;
using WindEngine.Textures.Formats;

namespace WindEngine.ResourcePacks
{
    public sealed record PackLimits(int MaxAssets = 16384, long MaxBytes = 2L << 30, int MaxCodeBytes = 16 << 20,
        int MaxAssetBytes = 128 << 20, int MaxDepth = 64);

    /// <summary>Verified single-file snapshot. No archive name is ever used as a local filesystem path.</summary>
    internal sealed class PackArchive : IDisposable
    {
        private readonly ContentArchive archive;
        internal PackManifest Manifest { get; }
        internal AssetPackage Assets { get; }
        internal Dictionary<string, byte[]> Code { get; } = new(StringComparer.Ordinal);
        internal bool Transferred { get; set; }

        private static ContentArchive Snapshot(string path, PackLimits limits, string cacheDirectory, CancellationToken cancellation)
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (input.Length > limits.MaxBytes)
            {
                throw new InvalidDataException("Package size limit exceeded.");
            }

            Directory.CreateDirectory(cacheDirectory);
            // Pin only the private copy, so replacing the source also works on Windows. The last
            // archive stream releases the delete-on-close handle, including on process termination.
            var file = new FileStream(Path.Combine(cacheDirectory, Path.GetRandomFileName()), FileMode.CreateNew,
                FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose | FileOptions.RandomAccess);
            try
            {
                byte[] buffer = new byte[65536];
                int read;
                while ((read = input.Read(buffer)) != 0)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (file.Position > limits.MaxBytes - read)
                    {
                        throw new InvalidDataException("Package size limit exceeded.");
                    }

                    file.Write(buffer, 0, read);
                }
                file.Position = 0;
                return new ContentArchive(file);
            }
            catch { file.Dispose(); throw; }
        }

        internal PackArchive(string path, GameProfile profile, PackLimits limits, CancellationToken cancellation,
            string cacheDirectory = null)
        {
            var file = new FileInfo(path);
            if (file.Length > limits.MaxBytes)
            {
                throw new InvalidDataException("Package size limit exceeded.");
            }

            archive = cacheDirectory == null ? new ContentArchive(path) : Snapshot(path, limits, cacheDirectory, cancellation);
            try
            {
                var names = new HashSet<string>(archive.Names, StringComparer.Ordinal);
                long total = 0;
                void Verify(string name, long maxBytes, string expected = null)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (!names.Remove(name))
                    {
                        throw new InvalidDataException($"Missing archive member: {name}");
                    }

                    var info = archive.Entry(name);
                    total = checked(total + info.Length);
                    if (info.Length > maxBytes || total > limits.MaxBytes || expected != null && info.Hash != expected)
                    {
                        throw new InvalidDataException($"Invalid size or digest: {name}");
                    }

                    using var data = archive.OpenRead(name);
                    if (!SHA256.HashData(data).AsSpan().SequenceEqual(Convert.FromHexString(info.Hash)))
                    {
                        throw new InvalidDataException($"Failed checksum: {name}");
                    }
                }
                byte[] Read(string name, long maxBytes)
                {
                    Verify(name, maxBytes);
                    using var data = archive.OpenRead(name);
                    var bytes = new byte[checked((int)data.Length)];
                    data.ReadExactly(bytes);
                    return bytes;
                }

                Manifest = PackManifest.Parse(new UTF8Encoding(false, true).GetString(Read("pack.json", 4 << 20)));
                Manifest.Validate(profile);
                if (!string.Equals(file.Extension, Manifest.Extension, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"Expected {Manifest.Extension} for this manifest.");
                }

                if (Manifest.AllAssets.Count() > limits.MaxAssets)
                {
                    throw new InvalidDataException("Too many assets.");
                }

                int remaining = limits.MaxCodeBytes;
                for (int i = 0; i < Manifest.Code.Length; i++)
                {
                    byte[] data = Read($"code-{i}.bin", remaining);
                    remaining -= data.Length;
                    Code.Add(Manifest.Code[i], data);
                }

                if (Manifest.AllAssets.Any())
                {
                    Verify("assets.catalog", 16 << 20);
                    Assets = new AssetPackage(Manifest.Id, "assets.catalog", archive);
                    foreach (var bundle in Assets.Catalog.Bundles.DistinctBy(x => x.Hash))
                    {
                        string name = bundle.Hash + ".bundle";
                        Verify(name, bundle.Length, bundle.Hash);
                        if (archive.Entry(name).Length != bundle.Length)
                        {
                            throw new InvalidDataException($"Invalid bundle length: {name}");
                        }
                    }
                    ValidateCatalog(profile, limits, cancellation);
                }
                if (names.Count != 0)
                {
                    throw new InvalidDataException($"Unrecognized archive member: {names.First()}");
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void ValidateCatalog(GameProfile profile, PackLimits limits, CancellationToken cancellation)
        {
            var declared = Manifest.AllAssets.ToDictionary(a => a.Id, StringComparer.Ordinal);
            var exposed = profile.Resources.ToDictionary(a => a.Id, StringComparer.Ordinal);
            var records = Assets.Catalog.Resources;
            var descriptors = Assets.Descriptors.ToDictionary(d => d.Id.Name, StringComparer.Ordinal);
            var verified = new HashSet<(string, AssetBlob)>();
            var pages = new Dictionary<string, AssetRecord>(StringComparer.Ordinal);
            var referenced = new HashSet<string>(StringComparer.Ordinal);
            var sprites = new Dictionary<string, PackAtlas>(StringComparer.Ordinal);
            var owners = new Dictionary<string, PackAtlas>(StringComparer.Ordinal);
            foreach (var atlas in Manifest.Atlases)
            {
                for (int i = 0; i < atlas.Images.Length; i++)
                {
                    sprites.Add(atlas.Images[i].Id, atlas);
                    owners.Add(atlas.PageId(i), atlas);
                }
            }
            foreach (var r in records)
            {
                if (r.Properties?.Keys.Any(key => key.StartsWith(ResourceVariant.Prefix, StringComparison.Ordinal)) == true)
                    throw new InvalidDataException("Only the trusted game catalog can declare variant mappings.");
                if (owners.TryGetValue(r.Id, out var owner) && r.Type == "wind.image" &&
                    r.Version == 1 && r.Group == owner.Group && r.Texture != null && r.Dependencies.Count == 0)
                    pages.Add(r.Id, r);
            }

            if (records.Count != declared.Count + pages.Count || pages.Count > declared.Count)
            {
                throw new InvalidDataException("Catalog does not match manifest.");
            }

            long bytes = 0;
            foreach (var r in records)
            {
                cancellation.ThrowIfCancellationRequested();
                bool page = pages.ContainsKey(r.Id);
                declared.TryGetValue(r.Id, out var item);
                if (!page && (item == null || item.Type != r.Type || item.Group != r.Group || item.Version != r.Version) ||
                    r.Location is not { } location || location.Length > limits.MaxAssetBytes ||
                    location.StoredLength > limits.MaxAssetBytes || (bytes = checked(bytes + location.Length)) > limits.MaxBytes)
                {
                    throw new InvalidDataException($"Invalid or oversized asset: {r.Id}");
                }
                // Texture conversion and resident data caches trust blob digests. The archive's
                // directory and catalog both come from the player, so verify decoded bytes too.
                if (verified.Add((r.BlobBundle, location)))
                {
                    using var data = Assets.Acquire(descriptors[r.Id], ResourcePayloadUsage.Transient);
                    if (!SHA256.HashData(data.Bytes.Span).AsSpan().SequenceEqual(Convert.FromHexString(r.Blob)))
                    {
                        throw new InvalidDataException($"Asset checksum failed: {r.Id}");
                    }
                }
                if (r.Type == "wind.image")
                {
                    int w, h;
                    if (sprites.TryGetValue(r.Id, out var atlas))
                    {
                        var descriptor = descriptors[r.Id];
                        if (r.Texture != null || location.Length != 0 || !AtlasRegion.TryRead(descriptor, out var region) ||
                            !pages.TryGetValue(region.Parent, out var parent) || owners[region.Parent].Id != atlas.Id ||
                            !r.Dependencies.SequenceEqual([region.Parent]) ||
                            region.Width < 1 || region.Height < 1 || region.X < 0 || region.Y < 0 ||
                            region.X > parent.Texture.Mips[0].Width - (long)region.Width ||
                            region.Y > parent.Texture.Mips[0].Height - (long)region.Height)
                        {
                            throw new InvalidDataException($"Invalid atlas region: {r.Id}");
                        }

                        referenced.Add(region.Parent);
                        w = region.Width;
                        h = region.Height;
                    }
                    else
                    {
                        if (r.Texture == null || r.Properties?.ContainsKey("atlas") == true)
                        {
                            throw new InvalidDataException($"Expected compiled image: {r.Id}");
                        }

                        TextureLayout.ValidateStorage(r.Texture, location.Length);
                        string requested = (page ? owners[r.Id].Format : item.Format) ?? Manifest.TextureFormat;
                        string encoding = TextureFormatInfo.CanonicalName(requested.ToLowerInvariant());
                        var level = r.Texture.Mips[0];
                        int limit = page ? Manifest.MaxTextureSize : Math.Min(item.MaxSize ?? Manifest.MaxTextureSize, Manifest.MaxTextureSize);
                        // The shared encoder may reduce an ASTC footprint to fit a padded edge.
                        if (level.Width > limit || level.Height > limit ||
                            r.Texture.Encoding != encoding && !(TextureFormatInfo.TryAstc(encoding, out _, out bool hdr) &&
                            r.Texture.Encoding == (hdr ? "astc4x4-hdr" : "astc4x4")))
                            throw new InvalidDataException($"Unexpected texture size or encoding for {r.Id}.");

                        if (page)
                        {
                            if (ImageLayout.Read(r.Id, r.Properties) != new ImageLayout(null, null))
                                throw new InvalidDataException($"Invalid atlas page layout: {r.Id}.");
                            continue;
                        }

                        var first = r.Texture.Mips[0];
                        int Size(string key, int dimension) => r.Properties?.TryGetValue(key, out var text) == true
                            ? int.TryParse(text, out int n) && n > 0 && n <= dimension ? n : throw new InvalidDataException(key)
                            : dimension;
                        w = Size("contentWidth", first.Width);
                        h = Size("contentHeight", first.Height);
                    }
                    var layout = ImageLayout.Read(r.Id, r.Properties);
                    var expected = item.ResolveLayout(exposed);
                    if (item.Oversize == "resize" && expected.LogicalWidth == null && layout.LogicalWidth != null)
                        expected = expected with { LogicalWidth = layout.LogicalWidth, LogicalHeight = layout.LogicalHeight };
                    if (layout != expected || layout.Cols > (layout.LogicalWidth ?? w) || layout.Rows > (layout.LogicalHeight ?? h))
                        throw new InvalidDataException($"Unexpected image layout for {item.Id}.");
                }
                else if (r.Texture != null)
                {
                    throw new InvalidDataException($"Unexpected texture: {r.Id}");
                }
            }
            if (referenced.Count != pages.Count)
            {
                throw new InvalidDataException("Unreferenced atlas page.");
            }
        }

        public void Dispose()
        {
            if (!Transferred)
            {
                Assets?.Dispose();
            }

            archive.Dispose();
        }
    }
}
