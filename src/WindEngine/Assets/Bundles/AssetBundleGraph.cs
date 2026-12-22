using WindEngine.Assets.Catalog;
using WindEngine.Resources;

namespace WindEngine.Assets.Bundles;

internal sealed class AssetBundleGraph
{
    internal readonly Dictionary<string, AssetBundleInfo> Bundles;
    internal readonly VariantIndex Variants;
    internal readonly Dictionary<string, AssetRecord> Records;
    internal readonly ILookup<string, AssetRecord> Members;
    private readonly Dictionary<string, HashSet<ResourceId>> imports = new(StringComparer.Ordinal);

    internal AssetBundleGraph(AssetCatalog catalog)
    {
        Bundles = catalog.Bundles.ToDictionary(bundle => bundle.Name, StringComparer.Ordinal);
        Variants = new VariantIndex(catalog.Resources);
        Records = catalog.Resources.ToDictionary(r => r.Id, StringComparer.Ordinal);
        Members = catalog.Resources.ToLookup(r => r.Bundle, StringComparer.Ordinal);
        foreach (var asset in catalog.Resources)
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
                    foreach (string name in new[] { id.Name }.Concat(imported.Variants.Targets(id.Name)))
                    {
                        if (!imported.Records.TryGetValue(name, out var record)) continue;
                        pending.Push((package, record.Bundle));
                        found = true;
                    }
                }
                if (!found) throw new InvalidDataException($"Unresolved asset import '{id}' required by '{item.Name}'.");
            }
        }
    }
}
