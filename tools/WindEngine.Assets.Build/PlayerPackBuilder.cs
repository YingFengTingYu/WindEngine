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

            if (manifest.Assets.Length > limits.MaxAssets)
            {
                throw new InvalidDataException("Too many assets.");
            }

            var registry = new CompilerRegistry();
            registry.Register(new LocalizationCompiler());
            registry.Register(new FontCompiler());
            registry.Register(new FontStyleCompiler());
            registry.Register(new BundleImageCompiler(manifest.TextureFormat));
            foreach (var type in new[] { "wind.binary", "wind.sound", "wind.music" })
            {
                registry.Register(new PassthroughCompiler(type, null));
            }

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
                if (manifest.Assets.Length > 0)
                {
                    using var bundle = new AssetBundleBuilder(JsonSerializer.SerializeToElement(new { package = manifest.Id }));
                    if (manifest.UseAtlas)
                    {
                        var sprites = manifest.Assets.Where(a => a.Type == "wind.image").ToDictionary(a => a.Id);
                        var images = sprites.Values.Select(a => new { id = a.Id, source = Source(directory, a.Source) }).ToArray();
                        var atlas = JsonSerializer.SerializeToElement(new { id = "__windAtlas", group = "pages", images });
                        foreach (var record in AtlasCompiler.Compile(atlas, directory, manifest.TextureFormat))
                        {
                            if (sprites.TryGetValue(record.Id, out var sprite))
                            {
                                var properties = new Dictionary<string, string>(record.Properties);
                                sprite.ResolveLayout(exposed).Write(properties);
                                bundle.Add(record with { Group = sprite.Group, Properties = properties });
                            }
                            else bundle.Add(record);
                        }
                    }
                    foreach (var asset in manifest.Assets)
                    {
                        if (manifest.UseAtlas && asset.Type == "wind.image")
                        {
                            continue;
                        }

                        var compiler = registry.Get(asset.Type, asset.Version);
                        var path = Source(directory, asset.Source);
                        if (new FileInfo(path).Length > limits.MaxAssetBytes)
                        {
                            throw new InvalidDataException($"Source too large: {asset.Source}");
                        }

                        var properties = new Dictionary<string, string>();
                        if (asset.Type == "wind.image") asset.ResolveLayout(exposed).Write(properties);
                        var result = compiler.Compile(new(asset.Id, asset.Group, path, properties));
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
