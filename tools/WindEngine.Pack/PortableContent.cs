using WindEngine.Assets.Catalog;
using WindEngine.Assets.Storage;
using WindEngine.Assets.Bundles;
using System.Security.Cryptography;
using System.Text;

namespace WindEngine.Build;

internal static class PortableContent
{
    internal static void Build(string directory, string destination, bool startupOnly = false)
    {
        // Do not prune a concurrent writer's bundles before it commits its catalog.
        WithOutputLock(directory, _ =>
        {
            string[] candidates = Directory.GetFiles(directory, "*.bundle");
            var referenced = new HashSet<string>(StringComparer.Ordinal);
            var inventory = Inventory(directory, startupOnly, referenced);
            PublishArchive(destination, inventory, new LooseAssetStorage(directory));
            PruneBundles(candidates, referenced);
        });
    }

    internal static void WithOutputLock(string output, Action<string> action)
    {
        string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(output));
        if (OperatingSystem.IsWindows()) path = path.ToUpperInvariant();
        string key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path)));
        using var mutex = new Mutex(false, "WindPack-" + key);
        try { mutex.WaitOne(); }
        catch (AbandonedMutexException) { } // The previous process exited. We now own the mutex.
        try { action(key); }
        finally { mutex.ReleaseMutex(); }
    }

    private static void PruneBundles(string[] candidates, HashSet<string> referenced)
    {
        foreach (string path in candidates)
        {
            string name = Path.GetFileName(path);
            if (referenced.Contains(name) || name.Length != 64 + ".bundle".Length ||
                !name.EndsWith(".bundle", StringComparison.Ordinal) || name.AsSpan(0, 64).ContainsAnyExcept("0123456789abcdef"))
                continue;
            try
            {
                // Never remove a foreign file just because it has a digest-shaped name.
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) continue;
                using (var input = File.OpenRead(path))
                {
                    AssetBundle.ReadIndex(input);
                    input.Position = 0;
                    if (Convert.ToHexStringLower(SHA256.HashData(input)) != name[..64]) continue;
                }
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            {
                Console.Error.WriteLine($"Skipping bundle cleanup for {name}: {ex.Message}");
            }
        }
    }

    // Publish items may originate in project references and NuGet packages, with a different deployed name.
    internal static Dictionary<string, string> ReadPublishList(string list)
    {
        var sources = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in File.ReadLines(list))
        {
            int separator = item.IndexOf('|');
            if (separator <= 0) throw new InvalidDataException("Invalid asset publish item.");
            string name = Path.GetFileName(item[..separator].Replace('\\', '/'));
            string path = item[(separator + 1)..];
            if (!sources.TryAdd(name, path) && sources[name] != path)
            {
                using var first = File.OpenRead(sources[name]);
                using var other = File.OpenRead(path);
                if (!SHA256.HashData(first).AsSpan().SequenceEqual(SHA256.HashData(other)))
                    throw new InvalidDataException($"Different publish inputs target wind-assets/{name}.");
            }
        }

        return sources;
    }

    internal static void BuildFromPublishList(string list, string destination)
    {
        var sources = ReadPublishList(list);
        var storage = new LooseAssetStorage(name => File.OpenRead(sources[name]));
        var inventory = Inventory(storage, sources.Keys.Where(name => name.EndsWith(".catalog", StringComparison.Ordinal)), false);
        PublishArchive(destination, inventory, storage);
    }

    private static void PublishArchive(string destination, IReadOnlyDictionary<string, string> inventory, IAssetStorage storage)
    {
        if (destination.EndsWith(".catalog", StringComparison.OrdinalIgnoreCase) ||
            destination.EndsWith(".catalog.files", StringComparison.OrdinalIgnoreCase) ||
            destination.EndsWith(".bundle", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Use a separate output file for the content archive.");

        WithOutputLock(destination, key =>
        {
            // Publish appends to an existing file. Start clean even after a killed offline build.
            string temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination)), $".windpack-{key}.tmp");
            File.Delete(temporary);
            try
            {
                ContentArchive.Publish(temporary, inventory, storage);
                using (var archive = new ContentArchive(temporary))
                    if (!inventory.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(archive.Names))
                        throw new InvalidDataException("Incomplete content archive.");
                // On Windows Move(overwrite: true) can fail while an earlier snapshot is open with delete sharing.
                if (File.Exists(destination)) File.Replace(temporary, destination, null);
                else File.Move(temporary, destination);
            }
            finally { File.Delete(temporary); }
        });
    }

    internal static void Stage(string directory,string destination,bool startupOnly)
    {
        if (Path.GetFullPath(directory) == Path.GetFullPath(destination)) throw new ArgumentException("Use a separate deployment directory.");
        var inventory = Inventory(directory,startupOnly);
        Directory.CreateDirectory(destination);
        // Install the immutable content first so existing readers can finish using the previous catalog.
        foreach (var (name,hash) in inventory.OrderBy(p => p.Key.EndsWith(".catalog",StringComparison.Ordinal)))
        {
            string path = Path.Combine(destination,name), temp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                File.Copy(Path.Combine(directory,name),temp);
                using (var verify = File.OpenRead(temp))
                    if (Convert.ToHexStringLower(SHA256.HashData(verify)) != hash) throw new InvalidDataException($"Checksum mismatch for {name}.");
                File.Move(temp,path,true);
            }
            finally { File.Delete(temp); }
        }
    }

    private static Dictionary<string,string> Inventory(string directory, bool startupOnly, HashSet<string> referenced = null) =>
        Inventory(new LooseAssetStorage(directory), Directory.EnumerateFiles(directory).Select(Path.GetFileName)
            .Where(name => name.EndsWith(".catalog", StringComparison.OrdinalIgnoreCase)), startupOnly, referenced);

    private static Dictionary<string,string> Inventory(IAssetStorage storage, IEnumerable<string> catalogs, bool startupOnly,
        HashSet<string> referenced = null)
    {
        var files = new Dictionary<string,string>(StringComparer.Ordinal);
        var packages = new Dictionary<string, AssetBundleGraph>(StringComparer.Ordinal);
        var roots = new List<(AssetBundleGraph Package, IEnumerable<string> Requested)>();
        foreach (var name in catalogs.Order(StringComparer.Ordinal))
        {
            using var input = storage.OpenRead(name);
            files.Add(name,Convert.ToHexStringLower(SHA256.HashData(input)));
            input.Position = 0;
            var catalog = AssetMetadata.ReadCatalog(input);
            if (catalog?.Version != 1) throw new InvalidDataException($"Invalid catalog {name}.");
            var package = new AssetBundleGraph(catalog);
            packages.Add(catalog.Package, package);
            // Startup archives omit optional bundles. Their loose files are still live.
            referenced?.UnionWith(catalog.Bundles.Select(bundle => bundle.Hash + ".bundle"));
            roots.Add((package, startupOnly ? catalog.Startup : package.Bundles.Keys));
        }
        foreach (var root in roots)
            foreach (var (_, bundle) in AssetBundleGraph.Closure(root.Package, root.Requested, package => package,
                (_, name) => packages.GetValueOrDefault(name)))
            {
                AssetMetadata.ValidateHash(bundle.Hash);
                files.TryAdd(bundle.Hash + ".bundle", bundle.Hash);
            }
        if (files.Count == 0) throw new InvalidDataException("No catalogs found.");
        return files;
    }
}
