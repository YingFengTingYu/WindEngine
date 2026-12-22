using System.Text.Json;
using WindEngine.Assets.Catalog;
using WindEngine.Textures;
using WindEngine.Textures.Basis;

namespace WindEngine.Build;

// Estimate the full mip chain of each independently loadable texture. Identical
// blobs under different IDs may create separate device images. Sprite views and
// tiled-image manifests have no texture of their own.
internal sealed record TextureMemoryReport(TextureMemoryReport.Usage Total, TextureMemoryReport.Usage Startup,
    SortedDictionary<string, TextureMemoryReport.Usage> Groups)
{
    internal readonly record struct Footprint(long EstimatedBytes, long Rgba8Bytes, bool Basis);

    internal static Footprint Measure(AssetTextureInfo texture)
    {
        long rgba = texture.Mips.Sum(m => 4L * m.Width * m.Height);
        bool basis = BasisCapabilities.IsBasis(texture.Encoding);
        // A KTX2 container's payload length is unrelated to the transcode target.
        return new(basis ? rgba : texture.Mips.Sum(m => (long)m.Length), rgba, basis);
    }

    internal sealed class Usage(long? budgetBytes)
    {
        public int Count { get; private set; }
        public int BasisCount { get; private set; }
        public long EstimatedBytes { get; private set; }
        public long Rgba8Bytes { get; private set; }
        public string LargestTextureId { get; private set; }
        public long LargestTextureBytes { get; private set; }
        public long? BudgetBytes { get; } = budgetBytes;
        public long OverBudgetBytes => BudgetBytes is long limit ? Math.Max(0, EstimatedBytes - limit) : 0;

        internal void Add(string id, Footprint texture)
        {
            Count++;
            if (texture.Basis) BasisCount++;
            EstimatedBytes += texture.EstimatedBytes;
            Rgba8Bytes += texture.Rgba8Bytes;
            if (texture.EstimatedBytes > LargestTextureBytes)
            {
                LargestTextureId = id;
                LargestTextureBytes = texture.EstimatedBytes;
            }
        }
    }

    public bool Exceeded => Total.OverBudgetBytes > 0 || Startup.OverBudgetBytes > 0 ||
        Groups.Values.Any(group => group.OverBudgetBytes > 0);

    internal static TextureMemoryReport Analyze(JsonElement root, AssetBundleBuilder bundle, int? totalMiB)
    {
        root.TryGetProperty("textureBudget", out var budget);
        static long? Bytes(JsonElement scope, string key) =>
            scope.ValueKind == JsonValueKind.Object && scope.TryGetProperty(key, out var value)
                ? value.GetInt32() * 1048576L : null;
        var total = new Usage(totalMiB * 1048576L ?? Bytes(budget, "totalMiB"));
        var startup = new Usage(Bytes(budget, "startupMiB"));
        var groups = new SortedDictionary<string, Usage>(StringComparer.Ordinal);
        JsonElement groupBudgets = default;
        if (budget.ValueKind == JsonValueKind.Object) budget.TryGetProperty("groupsMiB", out groupBudgets);

        var initial = StartupBundles(root.GetProperty("package").GetString(), bundle);
        foreach (var record in bundle.Records)
        foreach (var file in record.Variants)
        {
            if (file.Texture == null) continue;
            var texture = Measure(file.Texture);
            total.Add(record.Id, texture);
            if (initial.Contains(file.Bundle)) startup.Add(record.Id, texture);
            if (!groups.TryGetValue(record.Group, out var group))
                groups.Add(record.Group, group = new Usage(Bytes(groupBudgets, record.Group)));
            group.Add(record.Id, texture);
        }
        return new(total, startup, groups);
    }

    // Follow local resource dependencies at bundle granularity. Imported packages
    // have separate manifests and budgets. Shared blob-only bundles own no textures.
    private static HashSet<string> StartupBundles(string package, AssetBundleBuilder bundle)
    {
        var records = bundle.Records.SelectMany(r => r.Variants).ToLookup(r => r.Bundle, StringComparer.Ordinal);
        var owners = bundle.Records.ToDictionary(r => r.Id, r => r.Variants, StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>(bundle.Startup);
        while (pending.TryPop(out string name))
        {
            if (!visited.Add(name)) continue;
            foreach (var record in records[name])
                foreach (string address in record.Dependencies)
                {
                    int split = address.IndexOf(':');
                    if (split >= 0 && address[..split] != package) continue;
                    if (owners.TryGetValue(address[(split + 1)..], out var files))
                        foreach (var file in files) pending.Push(file.Bundle);
                }
        }
        return visited;
    }

    internal void Print(string profile, bool verbose)
    {
        if (verbose)
            Console.WriteLine($"  textures: {Total.EstimatedBytes} bytes, startup={Startup.EstimatedBytes}, " +
                $"RGBA8={Total.Rgba8Bytes}, Basis count={Total.BasisCount}");
        Check("total", Total);
        Check("startup", Startup);
        foreach (var (name, group) in Groups) Check($"group '{name}'", group);

        void Check(string scope, Usage usage)
        {
            if (usage.OverBudgetBytes > 0)
                Console.Error.WriteLine($"windpack : error WIND001: [{profile}] Texture budget exceeded for {scope}: " +
                    $"{usage.EstimatedBytes} bytes, limit {usage.BudgetBytes}, over by {usage.OverBudgetBytes}. " +
                    $"Largest texture: {usage.LargestTextureId} ({usage.LargestTextureBytes} bytes).");
        }
    }
}
