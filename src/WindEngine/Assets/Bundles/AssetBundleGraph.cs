using WindEngine.Assets.Catalog;
using WindEngine.Resources;

namespace WindEngine.Assets.Bundles;

internal sealed class AssetBundleGraph
{
    internal readonly Dictionary<string, AssetBundleInfo> Bundles;
    internal readonly Dictionary<string, AssetRecord> Records;
    internal readonly ILookup<string, AssetRecord> Members;
    internal readonly HashSet<string> Pages;
    private readonly Dictionary<string, HashSet<ResourceId>> imports = new(StringComparer.Ordinal);

    internal AssetBundleGraph(AssetCatalog catalog)
    {
        Bundles = catalog.Bundles.ToDictionary(bundle => bundle.Name, StringComparer.Ordinal);
        Records = catalog.Resources.ToDictionary(r => r.Id, StringComparer.Ordinal);
        var sources = catalog.Resources.SelectMany(record => record.Variants);
        var pages = new HashSet<string>(sources.Where(v => v.Properties?.ContainsKey("atlas") == true)
            .Select(v => v.Properties["atlas"]), StringComparer.Ordinal);
        Members = catalog.Resources.SelectMany(r => r.Variants.Select(v => (r, v.Bundle)))
            .ToLookup(item => item.Bundle, item => item.r, StringComparer.Ordinal);
        foreach (var record in catalog.Resources)
            if (record.Type == "wind.tiled-image")
                foreach (var source in record.Variants)
                    foreach (string page in source.Dependencies) pages.Add(page);
        Pages = pages;
        foreach (var asset in sources)
            foreach (string address in asset.Dependencies)
            {
                if (!address.Contains(':')) continue;
                var id = ResourceId.Parse(address);
                if (id.Package == catalog.Package) continue;
                if (!imports.TryGetValue(asset.Bundle, out var external)) imports.Add(asset.Bundle, external = []);
                external.Add(id);
            }
    }

    // Each package resolves addresses against its own mounted snapshot.
    internal static IEnumerable<(T Package, AssetBundleInfo Bundle)> Closure<T>(T root, IEnumerable<string> requested,
        Func<T, AssetBundleGraph> graphOf, Func<T, string, T> resolve) where T : class
    {
        var pending = new Stack<(T Package, string Name)>();
        foreach (var name in requested) pending.Push((root, name));
        var visited = new HashSet<(T, string)>();
        while (pending.TryPop(out var item))
        {
            if (!visited.Add(item)) continue;
            var graph = graphOf(item.Package);
            var bundle = graph.Bundles[item.Name];
            yield return (item.Package, bundle);
            foreach (string dependency in bundle.Dependencies) pending.Push((item.Package, dependency));
            if (!graph.imports.TryGetValue(item.Name, out var external)) continue;
            foreach (var id in external)
            {
                var package = resolve(item.Package, id.Package);
                bool found = false;
                if (package != null)
                {
                    var imported = graphOf(package);
                    if (imported.Records.TryGetValue(id.Name, out var record))
                    {
                        foreach (var source in record.Variants) pending.Push((package, source.Bundle));
                        found = true;
                    }
                }
                if (!found) throw new InvalidDataException($"Unresolved asset import '{id}' required by '{item.Name}'.");
            }
        }
    }
}
