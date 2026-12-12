using WindEngine.Assets.Catalog;
using WindEngine.Assets.Storage;
using WindEngine.Assets.Bundles;
using System.Security.Cryptography;
using System.Text.Json;

namespace WindEngine.Build;

internal static class PortableContent
{
    internal static void Build(string directory,string destination,bool startupOnly = false) =>
        ContentArchive.Publish(destination,Inventory(directory,startupOnly),new LooseAssetStorage(directory));

    // Publish items may originate in project references and NuGet packages, with a different deployed name.
    internal static void BuildFromPublishList(string list, string destination)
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

        var storage = new LooseAssetStorage(name => File.OpenRead(sources[name]));
        var inventory = Inventory(storage, sources.Keys.Where(name => name.EndsWith(".catalog", StringComparison.Ordinal)), false);
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            ContentArchive.Publish(temporary, inventory, storage);
            File.Move(temporary, destination, overwrite: true);
        }
        finally { File.Delete(temporary); }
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

    private static Dictionary<string,string> Inventory(string directory,bool startupOnly) =>
        Inventory(new LooseAssetStorage(directory), Directory.EnumerateFiles(directory, "*.catalog").Select(Path.GetFileName), startupOnly);

    private static Dictionary<string,string> Inventory(IAssetStorage storage, IEnumerable<string> catalogs, bool startupOnly)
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
