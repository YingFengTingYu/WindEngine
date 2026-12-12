using WindEngine.Assets.Catalog;
using WindEngine.Assets.Storage;
using WindEngine.Resources.Loaders;
using System.Text.Json;
using WindEngine;
using WindEngine.Assets;
using WindEngine.Resources;
using WindEngine.Build;

internal static class AssetBundleTests
{
    internal static void RoundTrip()
    {
        string dir = Directory.CreateTempSubdirectory().FullName;
        using var manifest = JsonDocument.Parse("""{"package":"game","bundles":{"startup":["boot"],"rules":[{"match":"^.*$","name":"$0"}]}}""");
        byte[] shared = new byte[9000];
        try
        {
            var read = new List<string>();
            var storage = new LooseAssetStorage(name =>
            {
                read.Add(name);
                return File.OpenRead(Path.Combine(dir, name));
            });
            AssetPackage Build(bool reverse, byte value)
            {
                CompiledResource[] items = [
                    new("Init","boot","wind.binary",1,new byte[] {14}),
                    new("Art","outfit","wind.binary",1,new byte[] {value}, Dependencies: ["Copy"]),
                    new("Copy","outfit","wind.binary",1,shared),
                    new("Other","other","wind.binary",1,shared)];
                using var builder = new AssetBundleBuilder(manifest.RootElement);
                foreach (var item in reverse ? items.Reverse() : items) builder.Add(item);
                builder.Write(Path.Combine(dir, "game.catalog"));
                return new AssetPackage("game", "game.catalog", storage);
            }
            using var first = Build(false, 7);
            byte[] original = File.ReadAllBytes(Path.Combine(dir, "game.catalog"));
            if (!original.AsSpan(0, 8).SequenceEqual("WindCat4"u8)) throw new Exception("Unexpected catalog format.");
            foreach (byte[] invalid in new[] { original[..^1], original.Concat(new byte[] { 0 }).ToArray() })
            {
                try { AssetMetadata.ReadCatalog(new MemoryStream(invalid)); throw new Exception("Invalid catalog size accepted."); }
                catch (InvalidDataException) { }
            }
            using var repeat = Build(true, 7);
            if (!original.SequenceEqual(File.ReadAllBytes(Path.Combine(dir, "game.catalog")))) throw new Exception("Unstable catalog");
            using var changed = Build(true, 8);
            if (read.Any(name => name.EndsWith(".bundle", StringComparison.Ordinal))) throw new Exception("Mount opened art");
            var old = first.Catalog.Bundles.ToDictionary(b => b.Name);
            foreach (var b in changed.Catalog.Bundles)
                if ((old[b.Name].Hash != b.Hash) != (b.Name == "outfit")) throw new Exception("Update affected unrelated content");
            var sharedAsset = changed.Catalog.Resources.Single(r => r.Id == "Copy");
            if (sharedAsset.BlobBundle != changed.Catalog.Resources.Single(r => r.Id == "Other").BlobBundle ||
                !old["outfit"].Dependencies.Contains(sharedAsset.BlobBundle)) throw new Exception("Missing shared dependency");

            using var manager = new ResourceManager();
            manager.Register(new BinaryResourceLoader());
            manager.Mount(changed);
            var art = manager.Get<BinaryResource>(new("game","Art"));
            if (art.Bundle != "outfit") throw new Exception();
            using (var preload = art.BeginGroupPreload())
            {
                if (preload.Advance(TimeSpan.Zero)) throw new Exception("Unbounded preload");
                if (!preload.Advance(TimeSpan.FromMinutes(1))) throw new Exception("Preload did not finish");
                int reads = read.Count;
                using var lease = art.Load();
                if (lease.Value.Bytes.Span[0] != 8 || reads != read.Count) throw new Exception("Preloaded asset read again");
            }
            using var previous = first.Acquire(first.Descriptors.Single(d => d.Id.Name == "Art"));
            if (previous.Bytes.Span[0] != 7) throw new Exception("Old catalog changed");
        }
        finally { Directory.Delete(dir, true); }
    }
}
