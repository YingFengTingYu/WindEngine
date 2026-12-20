using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WindEngine.Video;

namespace WindEngine.Build;

internal sealed class ResourceBuildCommand
{
    private readonly List<string> plugins = [];
    private string manifestPath, profilesPath, output, codePath, inputsPath, cachePath, effectTarget, reportPath;
    private string selected, platform, explain;
    private bool allProfiles, disableCache, diagnostic, pruneProfile, strict;
    private int jobs = 1;
    private int? textureBudgetMiB, buildMemoryMiB;
    private DirectoryInfo temporary;

    private string TemporaryCatalog()
    {
        temporary ??= Directory.CreateTempSubdirectory("wind-check-");
        return Path.Combine(temporary.FullName, "test.catalog");
    }

    internal int Run(string[] args)
    {
        try
        {
            string command = args[0];
            int cacheLimitMiB = 0;
            diagnostic = command != "bundle";
            manifestPath = Path.GetFullPath(args[1]);
            int first = 2;
            if (!diagnostic) output = Path.GetFullPath(args[first++]);
            if (command == "explain") explain = args[first++];
            for (int i = first; i < args.Length; i++)
            {
                string option = args[i];
                if (option == "--no-cache") { disableCache = true; continue; }
                if (option == "--strict") { strict = true; continue; }
                if (option == "--prune-profile" && !diagnostic) { pruneProfile = true; continue; }
                if (option == "--all-profiles" && command == "validate") { allProfiles = true; continue; }
                if (++i == args.Length) throw new ArgumentException($"{option} requires a value.");
                string value = args[i];
                switch (option)
                {
                    case "--profiles": profilesPath = Path.GetFullPath(value); break;
                    case "--profile" when selected == null: selected = value; break;
                    case "--platform": platform = value; break;
                    case "--jobs": jobs = PositiveInteger(option, value); break;
                    case "--build-memory-mib": buildMemoryMiB = PositiveInteger(option, value); break;
                    case "--texture-budget-mib": textureBudgetMiB = PositiveInteger(option, value); break;
                    case "--cache": cachePath = Path.GetFullPath(value); break;
                    case "--cache-limit-mib" when cacheLimitMiB == 0:
                        cacheLimitMiB = PositiveInteger(option, value);
                        break;
                    case "--inputs" when !diagnostic: inputsPath = Path.GetFullPath(value); break;
                    case "--code" when !diagnostic: codePath = Path.GetFullPath(value); break;
                    case "--effect-target" when effectTarget == null: effectTarget = value; break;
                    case "--plugin": plugins.Add(Path.GetFullPath(value)); break;
                    case "--report": reportPath = Path.GetFullPath(value); break;
                    default: throw new ArgumentException($"Unknown or duplicate option: {option}");
                }
            }

            if (disableCache && (cachePath != null || cacheLimitMiB != 0))
                throw new ArgumentException("Cache settings cannot be combined with --no-cache.");
            if (allProfiles && (selected != null || platform != null))
                throw new ArgumentException("--all-profiles cannot be combined with --profile or --platform.");
            if (diagnostic) output = TemporaryCatalog();
            if (!disableCache) cachePath ??= Path.Combine(Path.GetDirectoryName(output), ".wind-cache");
            profilesPath ??= ResourceProfiles.FindSharedFile(manifestPath);
            if (reportPath != null && (new[] { manifestPath, profilesPath, output, output + ".files", inputsPath, codePath,
                Path.ChangeExtension(output, ".wprofile") }.Concat(plugins).Contains(reportPath, StringComparer.OrdinalIgnoreCase) ||
                inputsPath != null && reportPath.StartsWith(inputsPath + ".", StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("Choose a separate output file for --report.");
            byte[] manifest = File.ReadAllBytes(manifestPath);
            byte[] shared = profilesPath == null ? null : File.ReadAllBytes(profilesPath);
            string[] variants = allProfiles ? [null, .. ResourceProfiles.Names(manifest, shared)] : [selected];
            bool failed = false;
            List<ResourceReport> reports = [];
            foreach (string name in variants)
            {
                try
                {
                    var root = ResourceProfiles.Resolve(manifest, name, platform, shared, diagnostic || reportPath != null, strict);
                    var report = Compile(root);
                    if (report == null) continue;
                    report.Print(command, explain);
                    reports.Add(report);
                }
                catch (Exception error) when (allProfiles)
                {
                    Console.Error.WriteLine($"[{name ?? "default"}] {error.Message}");
                    failed = true;
                }
            }
            if (reportPath != null && !failed)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(reportPath));
                BuildFiles.WriteAtomically(reportPath, JsonSerializer.SerializeToUtf8Bytes(reports, new JsonSerializerOptions
                {
                    WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase
                }));
            }
            // A complete over-budget report is useful to CI even though the command fails.
            failed |= reports.Any(report => report.TextureMemory.Exceeded);
            if (!failed && cacheLimitMiB > 0) ResourceBuildCache.Trim(cachePath, cacheLimitMiB * 1024L * 1024);
            return failed ? 1 : 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
        finally { temporary?.Delete(recursive: true); }
    }

    private static int PositiveInteger(string option, string value) =>
        int.TryParse(value, out int n) && n > 0 ? n : throw new ArgumentException($"Expected a positive integer for {option}.");

    private ResourceReport Compile(JsonElement root)
    {
        List<PluginContext> contexts = [];
        try
        {
            CompilerRegistry registry = new();
            registry.Register(new PassthroughCompiler("wind.binary", "global::WindEngine.Resources.BinaryResource"));
            registry.Register(new LocalizationCompiler());
            registry.Register(new FontCompiler());
            registry.Register(new FontStyleCompiler());
            var effects = new RenderEffectCompiler();
            if (effectTarget != null) effects.Target = effectTarget;
            registry.Register(effects);
            registry.Register(new PassthroughCompiler("wind.sound", "global::WindEngine.Audio.Playback.SoundClip"));
            registry.Register(new PassthroughCompiler("wind.music", "global::WindEngine.Audio.Playback.MusicTrack"));
            registry.Register(new PassthroughCompiler(VideoClipLoader.ResourceType, "global::WindEngine.Video.VideoClip"));
            foreach (string pluginPath in plugins)
            {
                PluginContext context = new(pluginPath);
                contexts.Add(context);
                Assembly assembly = context.LoadFromAssemblyPath(pluginPath);
                Type[] types = assembly.GetTypes().Where(t => !t.IsAbstract && typeof(IResourceBuildPlugin).IsAssignableFrom(t)).ToArray();
                if (types.Length == 0)
                {
                    throw new InvalidDataException($"No build plugin in {pluginPath}");
                }

                foreach (Type type in types)
                {
                    ((IResourceBuildPlugin)Activator.CreateInstance(type)).Register(registry);
                }
            }

            using var bundle = new AssetBundleBuilder(root);
            string textureFormat = root.TryGetProperty("textureFormat", out var format) ? format.GetString() : "rgba8888";
            int maxTextureSize = root.TryGetProperty("maxTextureSize", out var limit) ? limit.GetInt32() : 4096;
            registry.Register(new BundleImageCompiler(textureFormat, maxTextureSize));
            var cache = new ResourceBuildCache(cachePath, textureFormat, maxTextureSize);
            cache.Track(manifestPath);
            if (profilesPath != null) cache.Track(profilesPath);
            string package = root.GetProperty("package").GetString();
            var atlasPages = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in root.GetProperty("resources").EnumerateArray())
            {
                string type = item.GetProperty("type").GetString();
                if (type == "wind.tiled-image") continue;
                int version = item.TryGetProperty("version", out var v) ? v.GetInt32() : 1;
                if (registry.Get(type, version) is IAtlasPageProvider provider)
                {
                    string path = Path.GetFullPath(item.GetProperty("source").GetString(), Path.GetDirectoryName(manifestPath));
                    foreach (var page in provider.GetAtlasPages(path)) atlasPages.Add(page);
                }
            }
            bool needsReport = diagnostic || reportPath != null;
            var compilation = needsReport || buildMemoryMiB != null
                ? new BuildMemory(textureFormat, maxTextureSize, jobs, buildMemoryMiB) : null;
            using var queue = new ResourceCompilerQueue(jobs, cache, bundle, compilation);
            List<(string, string)> generated = new();
            foreach (JsonElement item in root.GetProperty("resources").EnumerateArray())
            {
                string id = item.GetProperty("id").GetString();
                string group = item.GetProperty("group").GetString();
                string type = item.GetProperty("type").GetString();
                int version = item.TryGetProperty("version", out JsonElement v) ? v.GetInt32() : 1;
                string sourceFile = Path.GetFullPath(item.GetProperty("source").GetString(), Path.GetDirectoryName(manifestPath));
                Dictionary<string, string> properties = new(StringComparer.Ordinal);
                if (item.TryGetProperty("properties", out JsonElement p))
                {
                    foreach (JsonProperty property in p.EnumerateObject())
                    {
                        properties.Add(property.Name, property.Value.GetString());
                    }
                }

                bool generateCode = !item.TryGetProperty("generateCode", out var generate) || generate.GetBoolean();
                var input = new ResourceBuildInput(id, group, sourceFile, properties);
                if (type == "wind.tiled-image" && version == 1)
                {
                    queue.Compile(input, null);
                    if (generateCode) generated.Add((id, "global::WindEngine.Textures.TiledImage"));
                    continue;
                }
                IResourceCompiler compiler = registry.Get(type, version);
                bool page = compiler is BundleImageCompiler && (atlasPages.Contains(id) || atlasPages.Contains(package + ":" + id));
                queue.Compile(input, compiler, page);
                if (generateCode) generated.Add((id, compiler.CSharpType));
            }

            if (root.TryGetProperty("localizationSources", out var localizationSources))
            {
                var compiler = registry.Get("wind.localization", 1);
                foreach (var sourceConfig in localizationSources.EnumerateArray())
                {
                    string directory = Path.GetFullPath(sourceConfig.GetProperty("directory").GetString(), Path.GetDirectoryName(manifestPath));
                    cache.Watch(Path.Combine(directory, "*.txt"));
                    string group = sourceConfig.GetProperty("group").GetString();
                    string prefix = sourceConfig.GetProperty("idPrefix").GetString();
                    foreach (string file in Directory.EnumerateFiles(directory).Order(StringComparer.Ordinal))
                    {
                        if (!string.Equals(Path.GetExtension(file), ".txt", StringComparison.Ordinal)) continue;
                        string locale = Path.GetFileNameWithoutExtension(file).ToLowerInvariant().Replace('_', '-');
                        if (locale.Split('-').Any(part => part.Length is < 1 or > 8 || part.Any(c => !char.IsAsciiLetterOrDigit(c))))
                            throw new InvalidDataException($"Expected a language tag as the filename: {file}");
                        var input = new ResourceBuildInput(prefix + locale, group, file, new Dictionary<string, string>());
                        queue.Compile(input, compiler);
                    }
                }
            }

            queue.Complete();
            if (root.TryGetProperty("atlases", out JsonElement atlases))
            {
                foreach (JsonElement atlas in atlases.EnumerateArray())
                {
                    queue.Atlas(atlas, Path.GetDirectoryName(manifestPath));
                    // Packing order and physical pages depend on the target. The public API
                    // follows logical sprite declarations in their original manifest order.
                    foreach (var sprite in atlas.GetProperty("images").EnumerateArray())
                        if (!sprite.TryGetProperty("generateCode", out var generate) || generate.GetBoolean())
                            generated.Add((sprite.GetProperty("id").GetString(), "global::WindEngine.Graphics.Imaging.Image"));
                }
            }

            if (reportPath != null && cache.IsInput(reportPath))
                throw new ArgumentException("The report path cannot overwrite a build input.");
            string profile = ProfileBuilder.Create(root, bundle)?.ToJson();
            bool generateApi = codePath != null ||
                diagnostic && (root.TryGetProperty("namespace", out _) || root.TryGetProperty("class", out _));
            string code = generateApi ? ResourceCodeGenerator.Generate(package, root.GetProperty("namespace").GetString(),
                root.GetProperty("class").GetString(), generated, profile,
                root.TryGetProperty("internalAccess", out var access) && access.GetBoolean()) : null;
            var memory = needsReport || textureBudgetMiB != null || root.TryGetProperty("textureBudget", out _)
                ? TextureMemoryReport.Analyze(root, bundle, textureBudgetMiB) : null;
            // Rejected builds still produce diagnostics, but never publish a catalog,
            // generated API, bundle or successful MSBuild input snapshot.
            if (!needsReport && memory?.Exceeded == true)
            {
                memory.Print(package, false);
                throw new InvalidDataException("Resource build rejected by the texture budget.");
            }
            string catalog = memory?.Exceeded == true ? TemporaryCatalog() : output;
            Directory.CreateDirectory(Path.GetDirectoryName(catalog));
            PortableContent.WithOutputLock(Path.GetDirectoryName(catalog), _ => bundle.Write(catalog));
            var report = needsReport ? ResourceReport.Read(catalog, root, cache, textureFormat, maxTextureSize, memory, compilation) : null;
            if (compilation?.BudgetBytes != null)
                Console.WriteLine($"Build memory: estimated peak {compilation.PeakReservedBytes} bytes, " +
                    $"peak in-flight {compilation.PeakInFlight}, memory waits {compilation.MemoryWaits}, " +
                    $"unestimated serial jobs {compilation.UnestimatedJobs}.");
            if (diagnostic || memory?.Exceeded == true) return report;
            string profilePath = Path.ChangeExtension(output, ".wprofile");
            if (profile != null) BuildFiles.WriteAtomically(profilePath, Encoding.UTF8.GetBytes(profile));
            else if (pruneProfile) File.Delete(profilePath);
            if (codePath != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(codePath));
                BuildFiles.WriteAtomically(codePath, new UTF8Encoding(false).GetBytes(code.Replace("\n", "\r\n")));
            }

            if (inputsPath != null)
            {
                cache.WriteInputs(inputsPath);
                // Check the list itself before letting MSBuild use it as a set of paths.
                static string Digest(string path)
                {
                    using var stream = File.OpenRead(path);
                    return Convert.ToHexString(SHA256.HashData(stream));
                }
                BuildFiles.WriteAtomically(inputsPath + ".outputs", Encoding.ASCII.GetBytes(
                    Digest(output) + "," + Digest(output + ".files")));
            }
            if (!disableCache) Console.WriteLine($"Resource cache: {cache.Hits} hit(s), {cache.Misses} miss(es).");
            Console.WriteLine($"Packed {bundle.ResourceCount} resources into {output}");
            return report;
        }
        finally
        {
            foreach (var context in contexts) context.Unload();
        }
    }
}
