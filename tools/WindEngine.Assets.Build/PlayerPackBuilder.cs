using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WindEngine.Assets.Storage;
using WindEngine.ResourcePacks;

namespace WindEngine.Build
{

    /// <summary>Shared by windpack and Studio. Only compilers explicitly supplied by the host can run.</summary>
    public static class PlayerPackBuilder
    {
        public static string Source(string directory, string relative)
        {
            PackManifest.CheckPath(relative);
            string path = Path.GetFullPath(directory);
            foreach (string component in relative.Split('/'))
            {
                path = Path.Combine(path, component);
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new InvalidDataException($"Linked project paths are not supported: {relative}");
                }
            }
            return path;
        }

        public static void Save(string path, PackManifest manifest) =>
            BuildFiles.WriteAtomically(path, Encoding.UTF8.GetBytes(manifest.ToJson()));

        public static PackManifest Verify(string path, GameProfile profile, PackLimits limits = null)
        {
            using var archive = new PackArchive(path, profile, limits ?? new(), default);
            return archive.Manifest;
        }

        public static void Build(string directory, PackManifest manifest, GameProfile profile, string output,
            IEnumerable<IResourceCompiler> customCompilers = null, PackLimits limits = null)
        {
            limits ??= new();
            manifest.Validate(profile);
            var exposed = profile.Resources.ToDictionary(r => r.Id, StringComparer.Ordinal);
            output = Path.GetFullPath(output);
            if (!Path.GetExtension(output).Equals(manifest.Extension, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Output must be {manifest.Extension}.");
            }

            if (manifest.AllAssets.Count() > limits.MaxAssets)
            {
                throw new InvalidDataException("Too many assets.");
            }

            var registry = CompilerRegistry.Create(manifest.TextureFormat, manifest.MaxTextureSize);
            foreach (var compiler in customCompilers ?? [])
            {
                registry.Register(compiler);
            }

            var staging = Directory.CreateTempSubdirectory("wind-player-");
            string FileAt(string name) => Path.Combine(staging.FullName, name);
            string temporary = output + "." + Guid.NewGuid().ToString("N") + manifest.Extension;
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            try
            {
                File.WriteAllText(FileAt("pack.json"), manifest.ToJson(), new UTF8Encoding(false));
                int remaining = limits.MaxCodeBytes;
                for (int i = 0; i < manifest.Code.Length; i++)
                {
                    string path = Source(directory, manifest.Code[i]);
                    long length = new FileInfo(path).Length;
                    if (length > remaining)
                    {
                        throw new InvalidDataException("Mod code exceeds limit.");
                    }

                    remaining -= (int)length;
                    File.Copy(path, FileAt($"code-{i}.bin"));
                }
                if (manifest.AllAssets.Any())
                {
                    using var bundle = new AssetBundleBuilder(JsonSerializer.SerializeToElement(new { package = manifest.Id }));
                    string CheckedSource(string relative)
                    {
                        string path = Source(directory, relative);
                        if (new FileInfo(path).Length > limits.MaxAssetBytes)
                            throw new InvalidDataException($"Source too large: {relative}");
                        return path;
                    }

                    // Apply trusted target layout before the same normalization and compilers used by bundle.
                    PackAsset Resolve(PackAsset asset)
                    {
                        asset = asset with { Source = CheckedSource(asset.Source) };
                        if (asset.Type != "wind.image" || asset.Target == null) return asset;
                        var layout = asset.ResolveLayout(exposed);
                        return asset with
                        {
                            LogicalWidth = layout.LogicalWidth, LogicalHeight = layout.LogicalHeight,
                            Cols = layout.Cols, Rows = layout.Rows, OffsetX = layout.OffsetX, OffsetY = layout.OffsetY,
                            AnimInfo = layout.AnimInfo
                        };
                    }

                    var inputs = manifest with
                    {
                        Resources = manifest.Resources.Select(Resolve).ToArray(),
                        Atlases = manifest.Atlases.Select(atlas => atlas with
                        {
                            Images = atlas.Images.Select(i => PackSprite.FromAsset(Resolve(i.ToAsset(atlas.Group)))).ToArray()
                        }).ToArray()
                    };
                    var root = ResourceProfiles.Resolve(JsonSerializer.SerializeToUtf8Bytes(inputs, PackJson.Default.PackManifest),
                        null, null, strict: true);
                    foreach (var atlas in root.GetProperty("atlases").EnumerateArray())
                        foreach (var record in AtlasCompiler.Compile(atlas, directory, manifest.TextureFormat, manifest.MaxTextureSize))
                            bundle.Add(record);

                    foreach (var (item, asset) in root.GetProperty("resources").EnumerateArray().Zip(inputs.Resources))
                    {
                        var compiler = registry.Get(asset.Type, asset.Version);
                        var result = compiler.Compile(ResourceProfiles.ReadInput(item, asset.Source));
                        if (result.Id != asset.Id || result.Group != asset.Group || result.Type != asset.Type || result.FormatVersion != asset.Version)
                        {
                            throw new InvalidDataException($"Compiler changed identity: {asset.Id}");
                        }

                        foreach (var dep in result.Dependencies ?? [])
                        {
                            var id = Resources.ResourceId.Resolve(manifest.Id, dep);
                            if (id.Package != manifest.Id && !manifest.Dependencies.Any(d => d.Id == id.Package))
                            {
                                throw new InvalidDataException($"Undeclared import: {dep}");
                            }

                            if (id.Package != manifest.Id)
                            {
                                bundle.DeclareImport(dep);
                            }
                        }
                        bundle.Add(result);
                    }
                    bundle.Write(FileAt("assets.catalog"));
                }
                var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
                foreach (var file in staging.EnumerateFiles())
                {
                    if (file.Extension == ".files")
                    {
                        continue;
                    }

                    using var input = file.OpenRead();
                    hashes.Add(file.Name, Convert.ToHexStringLower(SHA256.HashData(input)));
                }
                ContentArchive.Publish(temporary, hashes, new LooseAssetStorage(staging.FullName));
                Verify(temporary, profile, limits);
                File.Move(temporary, output, true);
            }
            finally
            {
                File.Delete(temporary);
                staging.Delete(true);
            }
        }
    }
}
