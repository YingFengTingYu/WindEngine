using WindEngine.Assets.Catalog;
using WindEngine.Assets.Storage;
using WindEngine.Assets.Delivery;
using WindEngine.App.Storage;
using System.Net;
using System.Text.Json;
using WindEngine.Assets;
using WindEngine.Build;

internal static class AssetDeliveryTests
{
    private static async Task VerifyArchiveRepair(string directory, string name, AssetCatalog catalog)
    {
        string path = Path.Combine(directory, "Game.content");
        var files = new LooseAssetStorage(directory);
        var hashes = catalog.Bundles.ToDictionary(b => b.Hash + ".bundle", b => b.Hash);
        hashes.Add(name, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(directory, name)))));
        ContentArchive.Publish(path, hashes, files);
        using var archive = new ContentArchive(path);
        using var snapshot = await AssetDelivery.OpenAsync("sample", name, archive, null, AssetNetworkPolicy.Offline);
        await snapshot.PrepareAsync(["skin"]);
        string file = catalog.Bundles.Single(b => b.Name == "skin").Hash + ".bundle";
        var entry = archive.Entry(file);
        var modified = File.GetLastWriteTimeUtc(path);
        using (var writer = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            writer.Position = entry.Offset + entry.Length - 1;
            int value = writer.ReadByte();
            writer.Position--;
            writer.WriteByte((byte)(value ^ 1));
        }
        File.SetLastWriteTimeUtc(path, modified);
        try { await snapshot.PrepareAsync(["skin"]); throw new Exception("Accepted corrupt archived bytes on reuse."); }
        catch (InvalidDataException) { }

        ContentArchive.Publish(path, hashes, files);
        using var repaired = new ContentArchive(path);
        if (repaired.Entry(file).Offset == entry.Offset || repaired.Entry(name) != archive.Entry(name))
            throw new Exception("Repair must replace only the damaged entry.");
        using var reopened = await AssetDelivery.OpenAsync("sample", name, repaired, null, AssetNetworkPolicy.Offline);
        await reopened.PrepareAsync(["skin"]);
        long length = new FileInfo(path).Length;
        ContentArchive.Publish(path, hashes, files);
        if (new FileInfo(path).Length != length) throw new Exception("An intact archive grew on republish.");
    }

    internal static async Task Run()
    {
        var root = Directory.CreateTempSubdirectory();
        var storage = GameStorage.InDirectory(root.FullName);
        var cache = storage.ContentDirectory;
        string name = "sample.catalog";
        var uri = new Uri("https://game.invalid/art/");
        using var manifest = JsonDocument.Parse("""{"package":"sample","bundles":{"startup":["home"],"rules":[{"match":".+","name":"$0"}]}}""");
        try
        {
            AssetCatalog Build(byte value)
            {
                using var builder = new AssetBundleBuilder(manifest.RootElement);
                builder.Add(new("Home","home","wind.binary",1,new byte[] {value}));
                builder.Add(new("Skin","skin","wind.binary",1,new byte[] {2}));
                builder.Write(Path.Combine(root.FullName,name));
                using var package = new AssetPackage("sample",name,new LooseAssetStorage(root.FullName));
                return package.Catalog;
            }
            using var gameManifest = JsonDocument.Parse("""{"package":"game","imports":["sample:Skin"]}""");
            using (var builder = new AssetBundleBuilder(gameManifest.RootElement))
            {
                builder.Add(new("Title","game","wind.binary",1,new byte[] {7}, Dependencies:["sample:Skin"]));
                builder.Write(Path.Combine(root.FullName,"game.catalog"));
            }
            var initial = Build(1);
            await VerifyArchiveRepair(root.FullName, name, initial);
            var boot = initial.Bundles.Single(b => b.Name == "home").Hash + ".bundle";
            int ownerThread = Environment.CurrentManagedThreadId;
            var restricted = new LooseAssetStorage(file =>
            {
                if (Environment.CurrentManagedThreadId != ownerThread) throw new Exception("Worker accessed the installation.");
                return File.OpenRead(Path.Combine(root.FullName, file));
            });
            using (var localOnly = await AssetDelivery.OpenAsync("sample", name, restricted, null, AssetNetworkPolicy.Offline))
                await localOnly.PrepareAsync(["skin"]);

            var remote = new Files(root.FullName);
            using var client = new HttpClient(remote);
            var hostRemote = new Files(root.FullName);
            using var hostClient = new HttpClient(hostRemote);
            storage.ContentHttpClient = hostClient;
            var local = new LooseAssetStorage(file => file == boot || file == name
                ? File.OpenRead(Path.Combine(root.FullName,file)) : throw new FileNotFoundException(file)) { WorkerSafe = true };
            using var old = await AssetDelivery.OpenAsync("sample",name,local,cache,AssetNetworkPolicy.OnDemand,client,uri);
            if (remote.Requests.Count != 0) throw new Exception("Installed startup required network.");
            await Task.WhenAll(old.PrepareAsync(["skin"]),old.PrepareAsync(["skin"]));
            if (remote.Requests.Count != 1) throw new Exception("Repeated download.");
            string stage = Path.Combine(root.FullName, "bootstrap");
            PortableContent.Stage(root.FullName, stage, startupOnly:true);
            string skinFile = initial.Bundles.Single(b => b.Name == "skin").Hash + ".bundle";
            if (!File.Exists(Path.Combine(stage, skinFile))) throw new Exception("Startup stage omitted an imported asset.");
            var importCache = Path.Combine(root.FullName, "import-cache");
            using var imported = await AssetDelivery.OpenAsync("sample", name, local, importCache, AssetNetworkPolicy.OnDemand, client, uri);
            using var game = await AssetDelivery.OpenAsync("game", "game.catalog", new LooseAssetStorage(root.FullName), importCache,
                AssetNetworkPolicy.OnDemand, client, uri, importedPackages:[imported]);
            if (!File.Exists(Path.Combine(importCache, skinFile))) throw new Exception("Native startup omitted an imported asset.");
            using var held = new LooseAssetStorage(root.FullName).OpenRead(boot);
            int requestsBeforeUpdate = remote.Requests.Count;
            using var oldCatalog = old.OpenRead(name);
            if (oldCatalog.CanWrite) throw new Exception();
            Build(3);
            using var updated = await storage.OpenContentAsync("sample",name,local,AssetNetworkPolicy.CheckForUpdates,client,uri);
            await updated.PrepareAsync(["skin"]);
            if (remote.Requests.Count != requestsBeforeUpdate + 2 || !File.Exists(Path.Combine(cache,name))) throw new Exception("Expected only catalog and changed startup bundle.");
            Build(4);
            remote.Corrupt = true;
            try { await AssetDelivery.OpenAsync("sample",name,local,cache,AssetNetworkPolicy.CheckForUpdates,client,uri); throw new Exception("Accepted corruption."); }
            catch (InvalidDataException) { }
            Directory.CreateDirectory(storage.CacheDirectory);
            Directory.Delete(storage.CacheDirectory, true);
            using var offline = await storage.OpenContentAsync("sample",name,null,AssetNetworkPolicy.Offline);
            await offline.PrepareAsync(["skin"]);
            if (offline.Catalog.Resources[0].Blob != updated.Catalog.Resources[0].Blob || old.Catalog.Resources[0].Blob == updated.Catalog.Resources[0].Blob)
                throw new Exception("Lost old snapshot or replaced the last verified catalog.");
            // An incomplete cached file must go through download verification before it can be used again.
            File.WriteAllBytes(Path.Combine(cache, skinFile), [0]);
            using var retry = await AssetDelivery.OpenAsync("sample",name,local,cache,AssetNetworkPolicy.OnDemand,client,uri);
            try { await retry.PrepareAsync(["skin"]); throw new Exception("Accepted corrupt replacement."); }
            catch (InvalidDataException) { }
            remote.Corrupt = false;
            await retry.PrepareAsync(["skin"]);
            File.Delete(Path.Combine(cache, skinFile));
            await retry.PrepareAsync(["skin"]);
            using var restored = retry.OpenRead(skinFile);
            if (restored.Length != initial.Bundles.Single(b => b.Name == "skin").Length) throw new Exception("Truncated cache was not repaired.");

            // Equal-length damage must not be hidden by the filename or by a new remote catalog.
            var damaged = File.ReadAllBytes(Path.Combine(cache, skinFile));
            damaged[^1] ^= 1;
            restored.Dispose();
            var modified = File.GetLastWriteTimeUtc(Path.Combine(cache, skinFile));
            File.WriteAllBytes(Path.Combine(cache, skinFile), damaged);
            File.SetLastWriteTimeUtc(Path.Combine(cache, skinFile), modified);
            try { await offline.PrepareAsync(["skin"]); throw new Exception("Accepted same-size corruption offline."); }
            catch (InvalidDataException) { }
            using (var fallback = await AssetDelivery.OpenAsync("sample", name, new LooseAssetStorage(root.FullName),
                cache, AssetNetworkPolicy.Offline))
            {
                await fallback.PrepareAsync(["skin"]);
                using var recovered = fallback.OpenRead(skinFile);
                if (recovered.ReadByte() != 'W' || recovered.Seek(-1, SeekOrigin.End) < 0 || recovered.ReadByte() == damaged[^1])
                    throw new Exception("An invalid cached file masked the installed bundle.");
            }
            int requestsBeforeRepair = remote.Requests.Count;
            await Task.WhenAll(retry.PrepareAsync(["skin"]), retry.PrepareAsync(["skin"]));
            if (remote.Requests.Count != requestsBeforeRepair + 1 ||
                !File.ReadAllBytes(Path.Combine(cache, skinFile)).SequenceEqual(File.ReadAllBytes(Path.Combine(root.FullName, skinFile))))
                throw new Exception("Did not repair the requested hash exactly once.");
            if (old.Catalog.Bundles.Single(b => b.Name == "home").Hash + ".bundle" != boot ||
                old.Catalog.Bundles.Single(b => b.Name == "home").Hash == updated.Catalog.Bundles.Single(b => b.Name == "home").Hash)
                throw new Exception("Remote changes mutated a pinned installation.");
            await old.PrepareAsync(["home"]);
            await updated.PrepareAsync(["home"]);
            if (hostRemote.Requests.Count != 0) throw new Exception("The host client was used for offline or explicit-client delivery.");
            int explicitRequests = remote.Requests.Count;
            using var hostUpdate = await storage.OpenContentAsync("sample", name, local, AssetNetworkPolicy.CheckForUpdates, remoteDirectory: uri);
            if (hostRemote.Requests.Count != 2 || hostRemote.Requests[0] != name || remote.Requests.Count != explicitRequests)
                throw new Exception("Online delivery did not use the host's default client.");
        }
        finally { root.Delete(true); }
    }

    private sealed class Files(string dir) : HttpMessageHandler
    {
        internal readonly List<string> Requests = [];
        internal bool Corrupt;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellation)
        {
            var name = Path.GetFileName(request.RequestUri.AbsolutePath);
            lock (Requests) Requests.Add(name);
            var bytes = File.ReadAllBytes(Path.Combine(dir,name));
            if (Corrupt && name.EndsWith(".bundle",StringComparison.Ordinal)) bytes[^1] ^= 1;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        }
    }
}
