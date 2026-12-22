using System.Security.Cryptography;
using System.Text.Json;
using WindEngine.Assets.Bundles;
using WindEngine.Assets.Catalog;

namespace WindEngine.Build;

// Analyze the actual SDK copy list rather than guessing which projects contributed
// assets. The same catalog used in multiple references is counted only once.
internal static class ResourceAudit
{
    internal static int Run(string[] args)
    {
        try
        {
            string source = Path.GetFullPath(args[1]);
            string report = null;
            int? limit = null;
            bool catalogsOnly = false;
            for (int i = 2; i < args.Length; i++)
            {
                string option = args[i];
                if (option == "--catalogs-only" && args[0] == "audit-list") { catalogsOnly = true; continue; }
                if (++i == args.Length) throw new ArgumentException($"{option} requires a value.");
                switch (option)
                {
                    case "--texture-budget-mib" when int.TryParse(args[i], out int n) && n > 0: limit = n; break;
                    case "--report": report = Path.GetFullPath(args[i]); break;
                    default: throw new ArgumentException($"Invalid audit option or value: {option} {args[i]}.");
                }
            }
            var files = args[0] == "audit-list" ? PortableContent.ReadPublishList(source) :
                Directory.EnumerateFiles(source).Where(f => Path.GetExtension(f) is ".catalog" or ".bundle")
                    .ToDictionary(Path.GetFileName, StringComparer.Ordinal);
            if (report != null && (report.Equals(source, StringComparison.OrdinalIgnoreCase) ||
                files.Values.Contains(report, StringComparer.OrdinalIgnoreCase)))
                throw new ArgumentException("The report must not overwrite an audit input.");
            return Analyze(files, catalogsOnly, limit, report);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"windpack : error WIND002: {error.Message}");
            return 1;
        }
    }

    private sealed record Reference(string From, string To);

    private static int Analyze(Dictionary<string, string> files, bool catalogsOnly, int? limit, string report)
    {
        var catalogs = new SortedDictionary<string, AssetCatalog>(StringComparer.Ordinal);
        var bundles = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var (name, path) in files.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (!name.EndsWith(".catalog", StringComparison.Ordinal)) continue;
            using var stream = File.OpenRead(path);
            var catalog = AssetMetadata.ReadCatalog(stream);
            if (catalog.Version != 1 || !catalogs.TryAdd(catalog.Package, catalog))
                throw new InvalidDataException($"Unsupported catalog or duplicate package '{catalog.Package}' in {name}.");
            foreach (var bundle in catalog.Bundles)
            {
                AssetMetadata.ValidateHash(bundle.Hash);
                string file = bundle.Hash + ".bundle";
                if (!bundles.TryAdd(file, bundle.Length) && bundles[file] != bundle.Length)
                    throw new InvalidDataException($"Conflicting lengths for {file}.");
            }
        }
        if (catalogs.Count == 0) throw new InvalidDataException("No catalogs found.");
        if (!catalogsOnly)
            foreach (var (file, length) in bundles)
            {
                if (!files.TryGetValue(file, out string path)) throw new InvalidDataException($"Missing {file}.");
                using var stream = File.OpenRead(path);
                if (stream.Length != length || Convert.ToHexStringLower(SHA256.HashData(stream)) != file[..64])
                    throw new InvalidDataException($"Content checksum mismatch for {file}.");
            }

        var records = new SortedDictionary<string, AssetRecord>(StringComparer.Ordinal);
        foreach (var (package, catalog) in catalogs)
            foreach (var record in catalog.Resources)
                records.Add(package + ":" + record.Id, record);

        var referenced = new HashSet<string>(StringComparer.Ordinal);
        var imports = new List<Reference>();
        var unresolved = new List<Reference>();
        foreach (var (package, catalog) in catalogs)
            foreach (var record in catalog.Resources)
                foreach (string address in record.Variants.SelectMany(v => v.Dependencies).Distinct(StringComparer.Ordinal))
                {
                    string target = address.Contains(':') ? address : package + ":" + address;
                    bool external = !target.StartsWith(package + ":", StringComparison.Ordinal);
                    var link = new Reference(package + ":" + record.Id, target);
                    if (external) imports.Add(link);
                    referenced.Add(target);
                    if (records.ContainsKey(target)) continue;
                    // A class library can refer to a package supplied by the final application.
                    if (!external || !catalogsOnly)
                        throw new InvalidDataException($"Unresolved dependency {link.From} -> {link.To}.");
                    unresolved.Add(link);
                }

        var graphs = catalogs.ToDictionary(pair => pair.Key, pair => new AssetBundleGraph(pair.Value), StringComparer.Ordinal);
        var start = new HashSet<(AssetBundleGraph, string)>();
        if (unresolved.Count == 0)
            foreach (var (package, catalog) in catalogs)
                foreach (var (graph, bundle) in AssetBundleGraph.Closure(graphs[package], catalog.Startup,
                    graph => graph, (_, name) => graphs.GetValueOrDefault(name)))
                    start.Add((graph, bundle.Name));

        var total = new TextureMemoryReport.Usage(limit * 1048576L);
        var startup = new TextureMemoryReport.Usage(null);
        var groups = new SortedDictionary<string, TextureMemoryReport.Usage>(StringComparer.Ordinal);
        var packages = new SortedDictionary<string, TextureMemoryReport.Usage>(StringComparer.Ordinal);
        foreach (var (package, catalog) in catalogs)
        {
            var usage = packages[package] = new(null);
            foreach (var record in catalog.Resources)
            foreach (var source in record.Variants)
            {
                if (source.Texture == null) continue;
                string id = package + ":" + record.Id;
                var image = TextureMemoryReport.Measure(source.Texture);
                total.Add(id, image);
                usage.Add(id, image);
                if (start.Contains((graphs[package], source.Bundle))) startup.Add(id, image);
                if (!groups.TryGetValue(record.Group, out var group))
                    groups.Add(record.Group, group = new(null));
                group.Add(id, image);
            }
        }
        var memory = new TextureMemoryReport(total, startup, groups);
        var duplicates = records.SelectMany(r => r.Value.Variants.Select(v => (r.Key, Value: v)))
            .Where(p => p.Value.Location?.Length > 0)
            .GroupBy(p => p.Value.Blob, StringComparer.Ordinal).Where(g => g.Count() > 1)
            .Select(g => new { Hash = g.Key, Bytes = g.First().Value.Location.Length, Ids = g.Select(p => p.Key).ToArray() })
            .OrderByDescending(g => g.Bytes).ToArray();
        // No inbound edge does not prove an asset is unused: code can load it by ID.
        var roots = records.Keys.Where(id => !referenced.Contains(id)).ToArray();
        if (report != null)
        {
            var result = new
            {
                TextureMemory = memory, Packages = packages, StartupComplete = unresolved.Count == 0,
                StartupBundles = catalogs.Values.SelectMany(c => c.Startup.Select(name => c.Package + ":" + name)),
                Bundles = catalogs.Values.SelectMany(c => c.Bundles.Select(b => new AssetBundleInfo(
                    c.Package + ":" + b.Name, b.Hash, b.Length, b.Dependencies.Select(d => c.Package + ":" + d).ToArray()))),
                Resources = catalogs.Values.SelectMany(c => c.Resources.Select(r => ResourceReport.DescribeRecord(r, c.Package + ":"))),
                BundleBytes = bundles.Values.Sum(), Imports = imports, Unresolved = unresolved,
                DuplicatePayloads = duplicates, NoIncomingReferences = roots
            };
            Directory.CreateDirectory(Path.GetDirectoryName(report));
            BuildFiles.WriteAtomically(report, JsonSerializer.SerializeToUtf8Bytes(result, new JsonSerializerOptions
            {
                WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            }));
        }
        Console.WriteLine($"Application: {catalogs.Count} packages, {bundles.Count} unique bundles, {imports.Count} imports, " +
            $"{duplicates.Length} repeated payloads, {roots.Length} resources without incoming references.");
        memory.Print("application", true);
        if (unresolved.Count != 0) Console.WriteLine("Startup estimate unavailable until all imported packages are present.");
        return memory.Exceeded ? 1 : 0;
    }
}
