using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WindEngine.Build.Codecs;
using WindEngine.Textures.Formats;

namespace WindEngine.Build;

// Cache the compiler's output, before bundle assignment and compression. A single
// entry can stream many physical textures (tiles, or an atlas with sprite views).
internal sealed class ResourceBuildCache(string directory, string defaultFormat, int limit)
{
    private readonly SortedSet<string> inputs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> hashes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> toolsets = new(StringComparer.Ordinal);
    private readonly SortedSet<string> patterns = new(StringComparer.Ordinal);
    private bool watchManifestDirectory;
    internal void Watch(string pattern) => patterns.Add(pattern);
    internal void Track(string file) => inputs.Add(file);
    internal bool IsInput(string path) => inputs.Contains(path, StringComparer.OrdinalIgnoreCase);
    private int hits, misses;
    internal int Hits => hits;
    internal int Misses => misses;
    private readonly ConcurrentDictionary<string, string> status = new(StringComparer.Ordinal);
    internal string Status(string id) => status.GetValueOrDefault(id, "bypass");

    internal void WriteInputs(string path)
    {
        // MSBuild reads this list as the Inputs metadata of one manifest.
        static string Escape(string value) => value.Replace("%", "%25").Replace(";", "%3B");
        BuildFiles.WriteAtomically(path, Encoding.UTF8.GetBytes(string.Join(";", inputs.Select(Escape))));
        // Store the same ordered inputs as MSBuild's GetFileHash. Include the manifest
        // and shared profiles as well as the compiler inputs selected by this profile.
        BuildFiles.WriteAtomically(path + ".sha256", Encoding.ASCII.GetBytes(string.Join(",", inputs.Select(Digest))));
        if (watchManifestDirectory) BuildFiles.WriteAtomically(path + ".legacy", []);
        else File.Delete(path + ".legacy");
        BuildFiles.WriteAtomically(path + ".scan", Encoding.UTF8.GetBytes(string.Join(";", patterns.Select(Escape))));
    }

    private string Digest(string path)
    {
        if (hashes.TryGetValue(path, out string result)) return result;
        using var stream = File.OpenRead(path);
        return hashes[path] = Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private string Toolset(string assembly)
    {
        string folder = Path.GetDirectoryName(assembly);
        if (toolsets.TryGetValue(folder, out string stamp)) return stamp;
        var files = Directory.EnumerateFiles(folder).Where(path => Path.GetExtension(path) is ".dll" or ".so" or ".dylib" or ".exe" ||
            path.EndsWith(".deps.json", StringComparison.Ordinal)).Order(StringComparer.Ordinal);
        string native = Path.Combine(folder, "runtimes", RuntimeInformation.RuntimeIdentifier, "native");
        var binaries = files.Concat(Directory.Exists(native) ? Directory.EnumerateFiles(native).Order(StringComparer.Ordinal) : []);
        return toolsets[folder] = Key(binaries.Select(path => new { Name = Path.GetRelativePath(folder, path), Hash = Digest(path) }));
    }

    private static string Key(object value) => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    private object TextureSettings(string format, int size)
    {
        string encoding = TextureFormatInfo.CanonicalName((format ?? defaultFormat).ToLowerInvariant());
        return new { encoding, size, Encoder = TextureEncoders.PreferredEncoder(encoding) };
    }

    internal IEnumerable<CompiledResource> Compile(ResourceBuildInput input, IResourceCompiler compiler, bool page = false)
    {
        string type = compiler?.Type ?? "wind.tiled-image";
        bool plugin = compiler != null && compiler.GetType().Assembly != typeof(BundleImageCompiler).Assembly && compiler is not RenderEffectCompiler;
        var paths = new SortedSet<string>(StringComparer.Ordinal);
        string effect = null;
        if (compiler is RenderEffectCompiler shader)
        {
            effect = shader.CacheFingerprint(input.SourceFile, path => paths.Add(Path.GetFullPath(path)));
            // A .windfx.json sibling may be added later.
            if (shader.Target != null && (OperatingSystem.IsWindows() || shader.Target == "metal") &&
                input.SourceFile.EndsWith(".windfx", StringComparison.OrdinalIgnoreCase))
                Watch(input.SourceFile + ".json");
            if (Environment.GetEnvironmentVariable("WINDENGINE_HLSLCC_PATH") is { Length: > 0 } path && File.Exists(path))
                paths.Add(Path.GetFullPath(path));
        }
        else paths.Add(input.SourceFile);
        if (compiler is IResourceBuildInputs provider)
            foreach (string file in provider.GetAdditionalInputs(input))
                paths.Add(Path.GetFullPath(file, Path.GetDirectoryName(input.SourceFile)));
        inputs.UnionWith(paths);
        if (plugin && compiler is not IResourceBuildInputs)
        {
            watchManifestDirectory = true;
            return Build();
        }
        if (directory == null) return Build();

        object texture = null;
        if (compiler is BundleImageCompiler || compiler == null)
        {
            bool imported = compiler != null && Path.GetExtension(input.SourceFile).Equals(".ktx2", StringComparison.OrdinalIgnoreCase);
            int size = compiler is BundleImageCompiler image ? image.LimitFor(input) : limit;
            texture = imported ? new { size } : TextureSettings(input.Properties.GetValueOrDefault("format"), size);
        }
        var settings = new
        {
            input.Id, type, Version = compiler?.FormatVersion ?? 1, page, texture, effect,
            Properties = input.Properties.OrderBy(pair => pair.Key, StringComparer.Ordinal),
            Plugin = plugin ? new { input.Group, input.SourceFile, Compiler = compiler.GetType().AssemblyQualifiedName, Tool = Toolset(compiler.GetType().Assembly.Location) } : null,
            Files = paths.Select(file => new { File = plugin ? file : Path.GetExtension(file), Hash = Digest(file) })
        };
        return Cached(settings, input.Group, Build);

        IEnumerable<CompiledResource> Build()
        {
            if (compiler == null)
            {
                foreach (var tile in TiledImageCompiler.Compile(input, defaultFormat, limit)) yield return tile;
                yield break;
            }
            var result = compiler is BundleImageCompiler image ? image.Compile(input, page) : compiler.Compile(input);
            if (result.Id != input.Id || result.Group != input.Group || result.Type != type || result.FormatVersion != compiler.FormatVersion)
                throw new InvalidDataException("Compiler changed the resource identity/type contract.");
            yield return result;
        }
    }

    internal IEnumerable<CompiledResource> Atlas(JsonElement atlas, string folder)
    {
        var images = atlas.GetProperty("images").EnumerateArray().Select(sprite => new
        {
            Id = sprite.GetProperty("id").GetString(),
            Layout = AtlasCompiler.ReadLayout(sprite),
            File = Path.GetFullPath(sprite.GetProperty("source").GetString(), folder)
        }).ToArray();
        inputs.UnionWith(images.Select(i => i.File));
        IEnumerable<CompiledResource> Build() => AtlasCompiler.Compile(atlas, folder, defaultFormat, limit);
        if (directory == null) return Build();
        var settings = new
        {
            Atlas = atlas.GetProperty("id").GetString(),
            Texture = TextureSettings(atlas.TryGetProperty("format", out var format) ? format.GetString() : null, limit),
            Size = atlas.TryGetProperty("maxSize", out var size) ? size.GetInt32() : 2048,
            Padding = atlas.TryGetProperty("padding", out var padding) ? padding.GetInt32() : 1,
            Mipmaps = atlas.TryGetProperty("mipmaps", out var mipmaps) && bool.Parse(mipmaps.ToString()),
            Images = images.Select(i => new { i.Id, i.Layout, Extension = Path.GetExtension(i.File), Hash = Digest(i.File) })
        };
        return Cached(settings, atlas.GetProperty("group").GetString(), Build);
    }

    private IEnumerable<CompiledResource> Cached(object settings, string group, Func<IEnumerable<CompiledResource>> build)
    {
        string key = Key(new
        {
            Schema = 1, Host = RuntimeInformation.RuntimeIdentifier,
            Tool = Toolset(typeof(ResourceBuildCache).Assembly.Location), settings
        });
        // Discover dependencies and hash inputs on the coordinator. Only the
        // independent lookup, compilation and atomic cache write run on a worker.
        return ReadOrBuild(key, group, build);
    }

    private IEnumerable<CompiledResource> ReadOrBuild(string key, string group, Func<IEnumerable<CompiledResource>> build)
    {
        string folder = Path.Combine(directory, key[..2]);
        string path = Path.Combine(folder, key + ".wcache");
        using var hit = Open(path, key);
        if (hit != null)
        {
            Interlocked.Increment(ref hits);
            using var reader = new BinaryReader(hit);
            while (hit.Position < hit.Length)
            {
                var metadata = JsonSerializer.Deserialize<CompiledResource>(reader.ReadString());
                var data = new byte[reader.ReadInt32()];
                hit.ReadExactly(data);
                status[metadata.Id] = "hit";
                yield return metadata with { Data = data, Group = group };
            }
            yield break;
        }

        Interlocked.Increment(ref misses);
        Directory.CreateDirectory(folder);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        int fallbacks = TextureEncoders.FallbackCount;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            using (var writer = new BinaryWriter(stream))
            {
                stream.Position = SHA256.HashSizeInBytes;
                writer.Write(key);
                foreach (var item in build())
                {
                    status[item.Id] = "miss";
                    writer.Write(JsonSerializer.Serialize(item with { Data = default }));
                    writer.Write(item.Data.Length);
                    writer.Write(item.Data.Span);
                    yield return item;
                }
                if (fallbacks != TextureEncoders.FallbackCount) yield break;
                stream.Position = SHA256.HashSizeInBytes;
                byte[] checksum = SHA256.HashData(stream);
                stream.Position = 0;
                writer.Write(checksum);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    // Opt-in, oldest writes first. Only touch files in our two-level cache layout.
    // Concurrent readers can retain their open file and competing evictions are harmless.
    internal static void Trim(string directory, long capacity)
    {
        if (!Directory.Exists(directory)) return;
        try
        {
            var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint };
            var entries = new List<FileInfo>();
            long total = 0;
            foreach (var shard in new DirectoryInfo(directory).EnumerateDirectories("??", options))
            {
                if (shard.Name.Length != 2 || !shard.Name.All(char.IsAsciiHexDigitLower)) continue;
                foreach (var file in shard.EnumerateFiles("*.wcache", options))
                {
                    string key = Path.GetFileNameWithoutExtension(file.Name);
                    if (key.Length != 64 || !key.StartsWith(shard.Name, StringComparison.Ordinal) ||
                        !key.All(char.IsAsciiHexDigitLower)) continue;
                    total += file.Length;
                    entries.Add(file);
                }
            }
            if (total <= capacity) return;
            // The filename alone is not proof that a shared directory entry is ours.
            Span<byte> header = stackalloc byte[65];
            foreach (var entry in entries.OrderBy(file => file.LastWriteTimeUtc))
            {
                long length = entry.Length;
                try
                {
                    using (var stream = entry.Open(FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                    {
                        stream.Position = SHA256.HashSizeInBytes;
                        stream.ReadExactly(header);
                        if (header[0] != 64 || Encoding.ASCII.GetString(header[1..]) != Path.GetFileNameWithoutExtension(entry.Name))
                        {
                            total -= length;
                            continue;
                        }
                    }
                    entry.Delete();
                }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                total -= length;
                if (total <= capacity) break;
            }
            if (total > capacity) Console.Error.WriteLine("Resource cache still exceeds the requested limit.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Could not trim resource cache: {error.Message}");
        }
    }

    private static FileStream Open(string path, string key)
    {
        if (!File.Exists(path)) return null;
        FileStream stream = null;
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
            byte[] expected = reader.ReadBytes(SHA256.HashSizeInBytes);
            if (expected.AsSpan().SequenceEqual(SHA256.HashData(stream)))
            {
                stream.Position = SHA256.HashSizeInBytes;
                if (reader.ReadString() == key && stream.Position < stream.Length) return stream;
            }
        }
        catch (IOException) { }
        stream?.Dispose();
        return null;
    }
}
