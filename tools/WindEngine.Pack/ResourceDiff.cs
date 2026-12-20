using System.Text.Json;
using WindEngine.Assets.Catalog;
using Entry = WindEngine.Build.ResourceReport.Entry;

namespace WindEngine.Build;

internal static class ResourceDiff
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    // Read the subset common to manifest and application reports. Compilation
    // scheduling, cache hits and temporary file paths do not affect delivery.
    private sealed record Usage(long EstimatedBytes);
    private sealed record Memory(Usage Total, Usage Startup, Dictionary<string, Usage> Groups);
    private sealed record Snapshot(string Package, string[] Profiles, Memory TextureMemory, bool? StartupComplete,
        long? BundleBytes, string[] StartupBundles, AssetBundleInfo[] Bundles, Entry[] Resources)
    {
        internal (string Package, string Profile) Key => (Package, Profiles?.LastOrDefault());
        internal string Label => Package == null ? "application" : $"{Package}/{Key.Profile ?? "(default)"}";
        internal long Length => BundleBytes ?? Bundles.DistinctBy(b => b.Hash).Sum(b => b.Length);
        internal bool Legacy => Resources == null || Bundles == null || Resources.Any(r => r.Blob == null || r.MetadataHash == null);
    }

    private sealed record Bytes(long Before, long After)
    {
        public long Delta => After - Before;
    }

    private sealed record Change<T>(string Id, string Status, string[] Reasons, T Before, T After);
    private sealed record Comparison(string Package, string Status, string[] BeforeProfiles, string[] AfterProfiles,
        bool LimitedDetail, Bytes BundleBytes, long? NewBundleBytes, Bytes TextureBytes, Bytes StartupTextureBytes,
        bool? StartupBundlesChanged, IDictionary<string, Bytes> Groups,
        List<Change<AssetBundleInfo>> Bundles, List<Change<Entry>> Resources);

    internal static int Run(string[] args)
    {
        try
        {
            if (args is not [_, _, _] and not [_, _, _, "--report", _])
                throw new ArgumentException("Usage: windpack diff <before.json> <after.json> [--report file]");
            var before = Read(args[1]);
            var after = Read(args[2]);
            if ((before[0].Package == null) != (after[0].Package == null))
                throw new InvalidDataException("Compare two application reports or two manifest reports.");
            var results = new List<Comparison>();
            if (before.Length == 1 && after.Length == 1 && before[0].Package == after[0].Package)
                results.Add(Compare(before[0], after[0]));
            else
            {
                var left = before.ToDictionary(s => s.Key);
                var right = after.ToDictionary(s => s.Key);
                foreach (var key in left.Keys.Union(right.Keys).OrderBy(k => k.Package, StringComparer.Ordinal)
                    .ThenBy(k => k.Profile, StringComparer.Ordinal))
                    results.Add(Compare(left.GetValueOrDefault(key), right.GetValueOrDefault(key)));
            }
            if (args.Length == 5)
            {
                string path = Path.GetFullPath(args[4]);
                if (args[1..3].Any(p => Path.GetFullPath(p).Equals(path, StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException("Use a separate output file for the comparison.");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                BuildFiles.WriteAtomically(path, JsonSerializer.SerializeToUtf8Bytes(results, Json));
            }
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    private static Snapshot[] Read(string path)
    {
        using var file = File.OpenRead(path);
        using var doc = JsonDocument.Parse(file);
        var root = doc.RootElement;
        bool app = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("packages", out _);
        Snapshot[] snapshots = app ? [root.Deserialize<Snapshot>(Json)] : root.Deserialize<Snapshot[]>(Json);
        if (snapshots == null || snapshots.Length == 0 || snapshots.Any(s =>
            s?.TextureMemory is not { Total: not null, Startup: not null, Groups: not null } ||
            (app ? s.BundleBytes == null : s.Package == null || s.Profiles == null || s.Resources == null || s.Bundles == null)))
            throw new InvalidDataException($"Expected a windpack resource report: {path}.");
        return snapshots;
    }

    private static Comparison Compare(Snapshot before, Snapshot after)
    {
        var previous = before?.TextureMemory;
        var current = after?.TextureMemory;
        var groups = new SortedDictionary<string, Bytes>(StringComparer.Ordinal);
        foreach (string key in (previous?.Groups.Keys.AsEnumerable() ?? []).Union(current?.Groups.Keys.AsEnumerable() ?? []))
        {
            var delta = new Bytes(previous?.Groups.GetValueOrDefault(key)?.EstimatedBytes ?? 0,
                current?.Groups.GetValueOrDefault(key)?.EstimatedBytes ?? 0);
            if (delta.Delta != 0) groups.Add(key, delta);
        }

        bool inventory = (before == null || before.Resources != null && before.Bundles != null) &&
                         (after == null || after.Resources != null && after.Bundles != null);
        var bundles = inventory ? Changes(before?.Bundles, after?.Bundles, b => b.Name, BundleReasons) : [];
        var resources = inventory ? Changes(before?.Resources, after?.Resources, r => r.Id, ResourceReasons) : [];
        var oldHashes = (before?.Bundles ?? []).Select(b => b.Hash).ToHashSet(StringComparer.Ordinal);
        long? newBytes = inventory ? (after?.Bundles ?? []).DistinctBy(b => b.Hash)
            .Where(b => !oldHashes.Contains(b.Hash)).Sum(b => b.Length) : null;
        var lengths = new Bytes(before?.Length ?? 0, after?.Length ?? 0);
        var textures = new Bytes(previous?.Total.EstimatedBytes ?? 0, current?.Total.EstimatedBytes ?? 0);
        var startup = before?.StartupComplete == false || after?.StartupComplete == false ? null :
            new Bytes(previous?.Startup.EstimatedBytes ?? 0, current?.Startup.EstimatedBytes ?? 0);
        bool? startupChanged = before?.StartupBundles == null || after?.StartupBundles == null ? null :
            !before.StartupBundles.ToHashSet(StringComparer.Ordinal).SetEquals(after.StartupBundles);
        bool limited = before?.Legacy == true || after?.Legacy == true;
        string status = before == null ? "added" : after == null ? "removed" :
            resources.Count > 0 || bundles.Count > 0 || groups.Count > 0 || lengths.Delta != 0 || textures.Delta != 0 ||
            startup?.Delta is < 0 or > 0 || startupChanged == true || !(before.Profiles ?? []).SequenceEqual(after.Profiles ?? [])
                ? "changed" : limited ? "inconclusive" : "unchanged";

        Console.WriteLine($"[{before?.Label ?? "-"} -> {after?.Label ?? "-"}] {status}: " +
            $"bundles {lengths.Delta:+0;-0;0} bytes, textures {textures.Delta:+0;-0;0} bytes, " +
            $"startup {startup?.Delta.ToString("+0;-0;0") ?? "unknown"}, new bundle bytes {newBytes?.ToString() ?? "unknown"}");
        if (limited) Console.WriteLine("  Older report lacks full inventory or fingerprints. Some changes cannot be attributed.");
        foreach (var change in resources)
            Console.WriteLine($"  {change.Status} {change.Id} {string.Join(", ", change.Reasons)}");
        return new(before?.Package ?? after.Package, status, before?.Profiles, after?.Profiles, limited,
            lengths, newBytes, textures, startup, startupChanged, groups, bundles, resources);
    }

    private static List<Change<T>> Changes<T>(T[] before, T[] after, Func<T, string> id,
        Func<T, T, IEnumerable<string>> reasons) where T : class
    {
        var left = (before ?? []).ToDictionary(id, StringComparer.Ordinal);
        var right = (after ?? []).ToDictionary(id, StringComparer.Ordinal);
        List<Change<T>> changes = [];
        foreach (string key in left.Keys.Union(right.Keys).Order(StringComparer.Ordinal))
        {
            var a = left.GetValueOrDefault(key);
            var b = right.GetValueOrDefault(key);
            if (a == null || b == null) changes.Add(new(key, a == null ? "added" : "removed", [], a, b));
            else if (reasons(a, b).ToArray() is { Length: > 0 } fields)
                changes.Add(new(key, "changed", fields, a, b));
        }
        return changes;
    }

    private static IEnumerable<string> BundleReasons(AssetBundleInfo a, AssetBundleInfo b)
    {
        if (a.Hash != b.Hash) yield return "content";
        if (a.Length != b.Length) yield return "length";
        if (!a.Dependencies.SequenceEqual(b.Dependencies)) yield return "dependencies";
    }

    private static IEnumerable<string> ResourceReasons(Entry a, Entry b)
    {
        if (a.Type != b.Type) yield return "type";
        if (a.Source != b.Source) yield return "source";
        if (a.Group != b.Group) yield return "group";
        if (a.Bundle != b.Bundle) yield return "bundle";
        if (a.BlobBundle != null && b.BlobBundle != null && a.BlobBundle != b.BlobBundle) yield return "blobBundle";
        if (a.Blob != null && b.Blob != null && a.Blob != b.Blob) yield return "content";
        if (a.MetadataHash != null && b.MetadataHash != null && a.MetadataHash != b.MetadataHash) yield return "metadata";
        if (a.RequestedFormat != b.RequestedFormat) yield return "requestedFormat";
        if (a.MaxSize != b.MaxSize) yield return "maxSize";
        if (a.Encoding != b.Encoding) yield return "encoding";
        if ((a.Width, a.Height) != (b.Width, b.Height)) yield return "dimensions";
        if ((a.LogicalWidth, a.LogicalHeight) != (b.LogicalWidth, b.LogicalHeight)) yield return "logicalSize";
        if (a.MipCount != b.MipCount) yield return "mipCount";
        if (a.TextureBytes != b.TextureBytes) yield return "textureBytes";
        if (a.StoredBytes != b.StoredBytes) yield return "storedBytes";
        if (!a.Dependencies.SequenceEqual(b.Dependencies)) yield return "dependencies";
    }
}
