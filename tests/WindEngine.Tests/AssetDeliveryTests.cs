using WindEngine.Textures;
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

    internal static void Snapshot()
    {
        var names = new[] { "main" };
        var levels = new[] { new AssetMip(2, 2, 0, 16, 8) };
        var texture = new AssetTextureInfo("rgba8888", "opaque", "linear", levels);
        var images = new Dictionary<string, AssetTextureInfo> { ["a"] = texture };
        var properties = new Dictionary<string, string> { ["theme"] = "light" };
        var location = new AssetBlob(new string('c', 64), 0, 16, 16, false) { Images = images };
        var bundles = new[] { new AssetBundleInfo("main", new string('a', 64), 128, []),
            new AssetBundleInfo("next", new string('b', 64), 128, names) };
        var records = new[] { new AssetRecord("a", "group", "wind.image", 1, "main", "main", location.Hash,
            properties, names, texture) { Location = location } };
        var catalog = new AssetCatalog(1, "sample", names, bundles, records);
        byte[] encoded = AssetMetadata.WriteCatalog(catalog);
        names[0] = "invalid";
        levels[0] = new(1, 1, 0, 4, 4);
        properties.Clear();
        images.Clear();
        records[0] = null;
        bundles[0] = null;
        if (!encoded.SequenceEqual(AssetMetadata.WriteCatalog(catalog)) ||
            catalog.Resources[0].Location.Images["a"].Mips[0].Width != 2)
            throw new Exception("The catalog still shares builder state.");
        using var input = new MemoryStream(encoded);
        var read = AssetMetadata.ReadCatalog(input);
        CheckReadOnly(read.Startup);
        CheckReadOnly(read.Bundles);
        CheckReadOnly(read.Resources);
        CheckReadOnly(read.Bundles[1].Dependencies);
        CheckReadOnly(read.Resources[0].Dependencies);
        CheckReadOnly(read.Resources[0].Texture.Mips);
        if (read.Resources[0].Properties is IDictionary<string, string> map && !map.IsReadOnly)
            throw new Exception("Properties are mutable.");
        if (location.Images is IDictionary<string, AssetTextureInfo> textures && !textures.IsReadOnly)
            throw new Exception("Blob images are mutable.");
        if (!encoded.SequenceEqual(AssetMetadata.WriteCatalog(read))) throw new Exception("Catalog did not round-trip.");

        CheckRoot(read.Resources[0].Properties);
        CheckRoot(read.Resources[0].Properties.Keys);
        CheckRoot(read.Resources[0].Properties.Values);
        CheckRoot(location.Images);

        static void CheckRoot(object collection)
        {
            if (collection is System.Collections.ICollection items &&
                items.SyncRoot is Array or System.Collections.IDictionary { IsReadOnly: false })
                throw new Exception("The catalog exposed mutable backing storage through SyncRoot.");
        }

        static void CheckReadOnly<T>(IReadOnlyList<T> list)
        {
            CheckRoot(list);
            if (list is not IList<T> items) return;
            try { items[0] = items[0]; throw new Exception("Catalog exposes writable elements."); }
            catch (NotSupportedException) { }
        }
    }

    internal static async Task CatalogRecovery()
    {
        using var manifest = JsonDocument.Parse("""{"package":"sample","bundles":{"startup":["home"],"rules":[{"match":".+","name":"$0"}]}}""");
        var root = Directory.CreateTempSubdirectory();
        const string name = "sample.catalog";
        var uri = new Uri("https://game.invalid/content/");
        try
        {
            string installed = Path.Combine(root.FullName, "installed");
            string remote = Path.Combine(root.FullName, "remote");
            string cache = Path.Combine(root.FullName, "cache");
            string path = Path.Combine(cache, name);
            byte[] Build(string folder, byte value)
            {
                Directory.CreateDirectory(folder);
                using var builder = new AssetBundleBuilder(manifest.RootElement);
                builder.Add(new("Title", "home", "wind.binary", 1, new[] { value }));
                builder.Write(Path.Combine(folder, name));
                return File.ReadAllBytes(Path.Combine(folder, name));
            }

            byte[] localBytes = Build(installed, 1);
            byte[] remoteBytes = Build(remote, 2);
            var local = new LooseAssetStorage(installed);
            var handler = new Files(remote);
            using var client = new HttpClient(handler);
            using var initial = await AssetDelivery.OpenAsync("sample", name, local, cache, AssetNetworkPolicy.CheckForUpdates, client, uri);
            string Hash(AssetDelivery source) => source.Catalog.Bundles.Single().Hash;
            using (var cached = File.OpenRead(path))
                if (AssetMetadata.ReadCatalog(cached).Bundles.Single().Hash != Hash(initial)) throw new Exception("Cache is unreadable.");
            byte[] committed = File.ReadAllBytes(path);
            byte[] damaged = committed.ToArray();
            damaged[8] ^= 1; // Only the digest is damaged. The document still parses.
            File.WriteAllBytes(path, damaged);
            int requests = handler.Requests.Count;
            using (var offline = await AssetDelivery.OpenAsync("sample", name, local, cache, AssetNetworkPolicy.Offline))
            {
                if (Hash(offline) == Hash(initial) || !File.ReadAllBytes(path).SequenceEqual(damaged))
                    throw new Exception("Offline recovery modified the cache or mixed catalog versions.");
                await offline.PrepareAsync(["home"]);
                await initial.PrepareAsync(["home"]);
            }
            if (handler.Requests.Count != requests) throw new Exception("Offline repair used the network.");

            using (var repaired = await AssetDelivery.OpenAsync("sample", name, null, cache, AssetNetworkPolicy.OnDemand, client, uri))
            {
                using var stream = repaired.OpenRead(name);
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                if (!copy.ToArray().SequenceEqual(remoteBytes) || Hash(initial) != Hash(repaired) ||
                    handler.Requests.Count != requests + 1 || !File.ReadAllBytes(path).SequenceEqual(committed))
                    throw new Exception("Expected a catalog-only repair with exact source bytes.");
            }
            File.WriteAllBytes(path, [0]);
            using (var repaired = await AssetDelivery.OpenAsync("sample", name, local, cache, AssetNetworkPolicy.OnDemand, client, uri))
                if (Hash(initial) == Hash(repaired) || handler.Requests.Count != requests + 1)
                    throw new Exception("On-demand recovery ignored an intact installation.");
            if (!File.ReadAllBytes(Path.Combine(installed, name)).SequenceEqual(localBytes))
                throw new Exception("Repair modified the installation.");

            // Legacy catalog files remain usable. A failed update must not displace them.
            File.WriteAllBytes(path, remoteBytes);
            File.WriteAllBytes(Path.Combine(remote, name), [0]);
            try
            {
                using var bad = await AssetDelivery.OpenAsync("sample", name, local, cache, AssetNetworkPolicy.CheckForUpdates, client, uri);
                throw new Exception("Broken update was published.");
            }
            catch (InvalidDataException) { }
            using var legacy = await AssetDelivery.OpenAsync("sample", name, null, cache, AssetNetworkPolicy.Offline);
            if (Hash(initial) != Hash(legacy)) throw new Exception("A failed update replaced the last good catalog.");
            string startup = Path.Combine(cache, Hash(initial) + ".bundle");
            File.WriteAllBytes(startup, [0]);
            using (var safe = await AssetDelivery.OpenAsync("sample", name, local, cache, AssetNetworkPolicy.Offline))
                if (Hash(safe) == Hash(initial) || !File.ReadAllBytes(path).SequenceEqual(remoteBytes))
                    throw new Exception("A damaged startup bundle blocked offline startup or rewrote the cache.");
            File.Delete(startup);
            await Task.Run(async () =>
            {
                int owner = Environment.CurrentManagedThreadId;
                var restricted = new LooseAssetStorage(file =>
                {
                    if (owner != Environment.CurrentManagedThreadId) throw new Exception("Offline fallback left its owner thread.");
                    return local.OpenRead(file);
                });
                using var recovered = await AssetDelivery.OpenAsync("sample", name, restricted, cache, AssetNetworkPolicy.Offline);
                if (Hash(recovered) == Hash(initial)) throw new Exception("Thread-affine installation was ignored.");
            });
            using (var safe = await AssetDelivery.OpenAsync("sample", name, local, cache, AssetNetworkPolicy.Offline))
                if (Hash(safe) == Hash(initial)) throw new Exception("A dropped startup bundle blocked offline startup.");
            try
            {
                using var overlap = await AssetDelivery.OpenAsync("sample", name, local, installed, AssetNetworkPolicy.OnDemand, client, uri);
                throw new Exception("Writable cache overlaps the installation.");
            }
            catch (ArgumentException) { }
        }
        finally { root.Delete(true); }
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
            var importPlan = await game.PlanResourcesAsync(["Title", "Title"], new WindEngine.Resources.ResourceSelection());
            if (importPlan.BundleCount != 2 || importPlan.CachedBytes != importPlan.TotalBytes)
                throw new Exception("The plan must include the imported dependency exactly once.");
            await importPlan.ExecuteAsync(options: new() { AllowNetwork = () => false });
            if (importPlan.Progress.ReadyBundles != 2 || importPlan.Progress.NetworkBytes != 0)
                throw new Exception("The cached import plan required network access.");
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

            hostRemote.Paths.Clear();
            var android = Build(5);
            using var mobile = await storage.OpenProfileContentAsync("android", "sample", name, null,
                AssetNetworkPolicy.CheckForUpdates, remoteDirectory: uri);
            if (hostRemote.Paths.Count != 2 || hostRemote.Paths.Any(path => !path.StartsWith("/art/android/", StringComparison.Ordinal)))
                throw new Exception("Profile URL did not apply to both catalog and startup bundle.");
            var desktop = Build(6);
            using var desktopSnapshot = await storage.OpenProfileContentAsync("desktop", "sample", name, null,
                AssetNetworkPolicy.CheckForUpdates, remoteDirectory: uri);
            using var pinned = await storage.OpenProfileContentAsync("android", "sample", name, null, AssetNetworkPolicy.Offline);
            using var ordinary = await storage.OpenContentAsync("sample", name, null, AssetNetworkPolicy.Offline);
            if (pinned.Catalog.Resources[0].Blob != android.Resources[0].Blob ||
                desktopSnapshot.Catalog.Resources[0].Blob != desktop.Resources[0].Blob ||
                ordinary.Catalog.Resources[0].Blob != hostUpdate.Catalog.Resources[0].Blob)
                throw new Exception("Offline content crossed resource profiles.");
            try
            {
                using var invalid = await storage.OpenProfileContentAsync("../desktop", "sample", name, null, AssetNetworkPolicy.Offline);
                throw new Exception("Accepted a path as a profile.");
            }
            catch (ArgumentException) { }
        }
        finally { root.Delete(true); }
    }

    private sealed class Files(string dir) : HttpMessageHandler
    {
        internal readonly List<string> Requests = [];
        internal readonly List<string> Paths = [];
        internal bool Corrupt;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellation)
        {
            var name = Path.GetFileName(request.RequestUri.AbsolutePath);
            lock (Requests)
            {
                Requests.Add(name);
                Paths.Add(request.RequestUri.AbsolutePath);
            }
            var bytes = File.ReadAllBytes(Path.Combine(dir,name));
            if (Corrupt && name.EndsWith(".bundle",StringComparison.Ordinal)) bytes[^1] ^= 1;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        }
    }
}
