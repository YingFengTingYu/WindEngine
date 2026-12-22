#nullable enable annotations
using WindEngine.Assets.Catalog;
using WindEngine.Resources;
using WindEngine.Assets.Storage;
using WindEngine.Assets.Bundles;
using System.Security.Cryptography;

namespace WindEngine.Assets.Delivery;

/// <summary>Network policy is independent of which bundles the publisher installs.</summary>
public enum AssetNetworkPolicy { Offline, OnDemand, CheckForUpdates }

/// <summary>A catalog snapshot with a writable hash cache and an optional read-only installation.
/// Prepare requested bundle dependencies before loading their resources on the render thread.</summary>
public sealed class AssetDelivery : IAssetStorage, IDisposable
{
    private FileStream? contentLease;
    private bool disposed;
    private readonly int ownerThread = Environment.CurrentManagedThreadId;
    private readonly string name;
    private readonly byte[] catalogBytes;
    private readonly IAssetStorage? install;
    private readonly string? cache;
    private readonly HttpClient? http;
    private readonly Uri? remote;
    // A fallback is specific to this catalog snapshot, never to a logical bundle name.
    private readonly HashSet<string> useInstalled = new(StringComparer.Ordinal);
    private readonly AssetBundleGraph graph;
    private readonly ResourceSelection? initialSelection;
    private readonly IReadOnlyDictionary<string, AssetDelivery>? imports;
    private readonly SemaphoreSlim[] gates = Enumerable.Range(0, 8).Select(_ => new SemaphoreSlim(1)).ToArray();
    public bool WorkerSafe => install == null || install.WorkerSafe;
    public AssetCatalog Catalog { get; }

    private AssetDelivery(string package, string name, byte[] data, IAssetStorage? install, string? cache, HttpClient? http, Uri? remote, IReadOnlyDictionary<string, AssetDelivery>? imports, ResourceSelection? selection)
    {
        initialSelection = selection;
        this.name = name;
        catalogBytes = data;
        this.install = install;
        this.cache = cache;
        this.http = http;
        this.remote = remote;
        this.imports = imports;
        using var checkedPackage = new AssetPackage(package, name, this);
        Catalog = checkedPackage.Catalog;
        graph = new AssetBundleGraph(Catalog);
    }

    public static Task<AssetDelivery> OpenAsync(string package, string catalogName, IAssetStorage? install, string? cacheDirectory,
        AssetNetworkPolicy policy, HttpClient? client = null, Uri? remoteDirectory = null, CancellationToken cancellation = default, IEnumerable<AssetDelivery>? importedPackages = null) =>
        OpenSelectedAsync(null, package, catalogName, install, cacheDirectory, policy, client, remoteDirectory, cancellation, importedPackages);

    public static async Task<AssetDelivery> OpenSelectedAsync(ResourceSelection? selection, string package, string catalogName, IAssetStorage? install, string? cacheDirectory,
        AssetNetworkPolicy policy, HttpClient? client = null, Uri? remoteDirectory = null, CancellationToken cancellation = default, IEnumerable<AssetDelivery>? importedPackages = null)
    {
        LooseAssetStorage.ValidateName(catalogName);
        if (!catalogName.EndsWith(".catalog", StringComparison.Ordinal)) throw new ArgumentException("Expected a catalog file.");
        bool network = policy != AssetNetworkPolicy.Offline;
        if (!BclCompat.IsEnumDefined(policy) || network && (client == null || remoteDirectory == null || !remoteDirectory.IsAbsoluteUri ||
            !remoteDirectory.AbsolutePath.EndsWith('/') || string.IsNullOrEmpty(cacheDirectory)))
            throw new ArgumentException("Online asset delivery requires a client, remote directory and cache.");
        cancellation.ThrowIfCancellationRequested();
        if (network && install is LooseAssetStorage { DirectoryPath: { } directory } &&
            string.Equals(BclCompat.TrimEndingDirectorySeparator(Path.GetFullPath(directory)),
                BclCompat.TrimEndingDirectorySeparator(Path.GetFullPath(cacheDirectory!)),
                BclCompat.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new ArgumentException("Keep the writable content cache separate from the installation.", nameof(cacheDirectory));

        int openingThread = Environment.CurrentManagedThreadId;
        bool threadBound = install is { WorkerSafe: false };
        var imports = importedPackages?.ToDictionary(item => item.Catalog.Package, StringComparer.Ordinal);
        using var lease = new ContentLease(cacheDirectory, network);
        string? path = cacheDirectory == null ? null : Path.Combine(cacheDirectory, catalogName);
        var checkUpdates = policy == AssetNetworkPolicy.CheckForUpdates;
        AssetDelivery? snapshot = null;
        InvalidDataException? invalid = null;

        AssetDelivery Open(byte[] data)
        {
            if (threadBound && openingThread != Environment.CurrentManagedThreadId)
                throw new InvalidOperationException("Open a thread-affine installation on its application synchronization context.");
            try
            {
                return new AssetDelivery(package, catalogName, data, install, cacheDirectory, network ? client : null, remoteDirectory, imports, selection);
            }
            catch (Exception error) when (error is ArgumentException or FormatException or OverflowException)
            {
                throw new InvalidDataException($"Invalid asset catalog for {package}.", error);
            }
        }

        if (!checkUpdates && File.Exists(path))
        {
            try
            {
                using var input = LooseAssetStorage.OpenFile(path!);
                var data = await CatalogCache.ReadAsync(input, threadBound && SynchronizationContext.Current == null, cancellation);
                snapshot = Open(data);
            }
            catch (InvalidDataException error) { invalid = error; }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        // A complete catalog can still point to a missing or damaged startup bundle.
        // Fall back as a unit. Mixing bundles by name would invalidate the remote snapshot.
        if (!network && snapshot != null && install != null)
        {
            try
            {
                await snapshot.PrepareBundlesAsync(snapshot.Catalog.Startup, selection, cancellation);
                snapshot.contentLease = lease.Detach();
                return snapshot;
            }
            catch (Exception error) when (error is InvalidDataException or FileNotFoundException or DirectoryNotFoundException)
            {
                invalid = error as InvalidDataException ?? new InvalidDataException("Cached startup bundle unavailable.", error);
                snapshot = null;
            }
        }

        bool publish = network && snapshot == null;
        if (snapshot == null && !checkUpdates && install != null)
        {
            if (threadBound && openingThread != Environment.CurrentManagedThreadId)
                throw new InvalidOperationException("Open a thread-affine installation on its application synchronization context.");
            try
            {
                using var installed = TryOpen(install, catalogName);
                if (installed != null)
                {
                    string? hash = (install as ContentArchive)?.Entry(catalogName).Hash;
                    snapshot = Open(await CatalogCache.ReadAsync(installed, threadBound, cancellation, hash));
                }
            }
            catch (InvalidDataException error) { invalid = error; }
        }
        if (snapshot == null)
        {
            if (!network)
            {
                if (invalid != null) throw invalid;
                throw new FileNotFoundException("No offline asset catalog.", catalogName);
            }
            snapshot = Open(await CatalogCache.DownloadAsync(client!, new Uri(remoteDirectory!, catalogName), cancellation));
        }

        await snapshot.PrepareBundlesAsync(snapshot.Catalog.Startup, selection, cancellation).ConfigureAwait(false);
        if (publish)
            await CatalogCache.PublishAsync(path!, snapshot.catalogBytes, cancellation).ConfigureAwait(false);
        snapshot.contentLease = lease.Detach();
        return snapshot;
    }

    public Stream OpenRead(string fileName)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        LooseAssetStorage.ValidateName(fileName);
        if (fileName == name) return new MemoryStream(catalogBytes, writable:false);
        string path = cache == null ? null : Path.Combine(cache, fileName);
        bool installed;
        lock (useInstalled) installed = useInstalled.Contains(fileName);
        if (!installed && File.Exists(path)) return LooseAssetStorage.OpenFile(path);
        CheckInstallThread();
        return install?.OpenRead(fileName) ?? throw new FileNotFoundException("Prepare the requested bundle first.", fileName);
    }

    public Task PrepareAsync(IEnumerable<string> requested, CancellationToken cancellation = default) =>
        PrepareBundlesAsync(requested, initialSelection, cancellation);

    public Task PrepareBundlesAsync(IEnumerable<string> requested, ResourceSelection? selection, CancellationToken cancellation = default)
    {
        if (selection == null)
            return PreparePhysical(AssetBundleGraph.Closure(this, requested, package => package.graph,
                (package, name) => package.imports?.GetValueOrDefault(name)), cancellation);

        var selected = new HashSet<string>(StringComparer.Ordinal);
        var direct = new HashSet<string>(StringComparer.Ordinal);
        foreach (string bundle in requested)
        {
            if (!graph.Members.Contains(bundle)) direct.Add(bundle);
            foreach (var record in graph.Members[bundle])
                foreach (string name in graph.Variants.LogicalFor(record.Id))
                {
                    // Optional language-only sprites have no descriptor outside their locales.
                    var match = graph.Variants.Match(new ResourceId(Catalog.Package, name), selection);
                    if (graph.Records.ContainsKey(match.PhysicalId.Name)) selected.Add(name);
                }
        }
        return PreparePhysical(Selected(selected, selection).Concat(direct.Select(b => (this, graph.Bundles[b]))), cancellation);
    }

    /// <summary>Prefetch the selected records and their dependencies, including imported catalogs and shared blobs.</summary>
    public Task PrepareResourcesAsync(IEnumerable<string> names, ResourceSelection selection, CancellationToken cancellation = default) =>
        PreparePhysical(Selected(names, selection), cancellation);

    private IEnumerable<(AssetDelivery Package, AssetBundleInfo Bundle)> Selected(IEnumerable<string> names, ResourceSelection selection)
    {
        BclCompat.ThrowIfNull(selection);
        var visited = new HashSet<(AssetDelivery, string)>();
        var pending = new Stack<(AssetDelivery, string)>(names.Select(n => (this, n)));
        while (pending.TryPop(out var next))
        {
            var (package, name) = next;
            var index = package.graph;
            string target = index.Variants.Match(new ResourceId(package.Catalog.Package, name), selection).PhysicalId.Name;
            if (!visited.Add((package, target))) continue;
            if (!index.Records.TryGetValue(target, out var asset))
                throw new InvalidDataException($"No matching resource for {package.Catalog.Package}:{name}.");
            yield return (package, index.Bundles[asset.Bundle]);
            if (asset.BlobBundle != asset.Bundle) yield return (package, index.Bundles[asset.BlobBundle]);
            foreach (string address in asset.Dependencies)
            {
                var id = ResourceId.Resolve(package.Catalog.Package, address);
                var source = id.Package == package.Catalog.Package ? package : package.imports?.GetValueOrDefault(id.Package);
                if (source == null) throw new InvalidDataException($"Unresolved asset import {address}.");
                pending.Push((source, id.Name));
            }
        }
    }

    private Task PreparePhysical(IEnumerable<(AssetDelivery Package, AssetBundleInfo Bundle)> closure, CancellationToken cancellation)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        var physical = closure.DistinctBy(item => (item.Package, item.Bundle.Hash)).ToArray();
        var pending = new List<(AssetDelivery Package, AssetBundleInfo Bundle, bool Installed)>();
        foreach (var item in physical)
        {
            cancellation.ThrowIfCancellationRequested();
            BclCompat.ThrowIfDisposed(item.Package.disposed, item.Package);
            bool installed = false;
            if (!item.Package.WorkerSafe)
            {
                item.Package.CheckInstallThread();
                string file = item.Bundle.Hash + ".bundle";
                string cached = item.Package.cache == null ? null : Path.Combine(item.Package.cache, file);
                if (item.Package.http == null)
                {
                    // Keep a failed offline check on the owner thread. Opening the fallback
                    // catalog may require the same thread without a synchronization context.
                    item.Package.SelectLocal(file, cached, item.Bundle, false, cancellation);
                    continue;
                }
                installed = item.Package.HasInstalledBundle(file, item.Bundle, cancellation);
                if (installed && !File.Exists(cached))
                {
                    lock (item.Package.useInstalled) item.Package.useInstalled.Add(file);
                    continue;
                }
            }
            pending.Add((item.Package, item.Bundle, installed));
        }
        if (pending.Count == 0) return Task.CompletedTask;
        return BclCompat.ForEachAsync(pending, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellation },
            (item, token) => item.Package.EnsureAsync(item.Bundle, item.Installed, token));
    }

    private void CheckInstallThread()
    {
        if (!WorkerSafe && Environment.CurrentManagedThreadId != ownerThread)
            throw new InvalidOperationException("Access this installation from its owning application thread.");
    }

    private bool HasInstalledBundle(string file, AssetBundleInfo bundle, CancellationToken token)
    {
        // A snapshot pins offsets, but other writers can still change the file in place.
        using Stream? local = TryOpen(install, file);
        if (local == null) return false;
        if (install is ContentArchive archive && archive.Entry(file).Hash != bundle.Hash) return false;
        if (MatchesBundle(local, bundle, token)) return true;
        if (http == null && install is ContentArchive)
            throw new InvalidDataException($"Installed bundle checksum failed: {file}");
        return false;
    }

    private static bool MatchesBundle(Stream? input, AssetBundleInfo expected, CancellationToken token)
    {
        if (input == null || input.Length != expected.Length) return false;
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(65536);
        try
        {
            int count;
            while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
            {
                token.ThrowIfCancellationRequested();
                digest.AppendData(buffer, 0, count);
            }
            return AssetMetadata.FormatHash(digest.GetHashAndReset()) == expected.Hash;
        }
        finally { System.Buffers.ArrayPool<byte>.Shared.Return(buffer); }
    }

    private bool SelectLocal(string file, string? path, AssetBundleInfo bundle, bool installed, CancellationToken cancellation)
    {
        // Compare only against the hash of the requested snapshot (including imports).
        // Never modify the installation or retire a different version during repair.
        bool cached = File.Exists(path);
        if (cached)
        {
            using var input = LooseAssetStorage.OpenFile(path);
            if (MatchesBundle(input, bundle, cancellation))
            {
                lock (useInstalled) useInstalled.Remove(file);
                return true;
            }
        }
        if (installed || (WorkerSafe || http == null) && HasInstalledBundle(file, bundle, cancellation))
        {
            lock (useInstalled) useInstalled.Add(file);
            return true;
        }
        if (cached && http == null) throw new InvalidDataException($"Cached bundle checksum failed: {file}");
        if (http == null) throw new FileNotFoundException("Bundle unavailable offline.", file);
        return false;
    }

    private async ValueTask EnsureAsync(AssetBundleInfo bundle, bool installed, CancellationToken cancellation)
    {
        var gate = gates[(StringComparer.Ordinal.GetHashCode(bundle.Hash) & int.MaxValue) % gates.Length];
        await gate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            string file = bundle.Hash + ".bundle";
            string path = cache == null ? null : Path.Combine(cache, file);
            if (SelectLocal(file, path, bundle, installed, cancellation)) return;
            Directory.CreateDirectory(cache);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using var response = await http.GetAsync(new Uri(remote, file), HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                using var source = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
                {
                    byte[] buffer = new byte[65536];
                    int count;
                    while ((count = await source.ReadAsync(buffer, cancellation).ConfigureAwait(false)) > 0)
                    {
                        if (count > bundle.Length - output.Position) throw new InvalidDataException("Bundle exceeds its catalog length.");
                        hash.AppendData(buffer, 0, count);
                        await output.WriteAsync(buffer.AsMemory(0, count), cancellation).ConfigureAwait(false);
                    }
                    if (output.Position != bundle.Length || AssetMetadata.FormatHash(hash.GetHashAndReset()) != bundle.Hash)
                        throw new InvalidDataException("Downloaded bundle checksum failed.");
                    output.Flush(true);
                }
                BclCompat.MoveFile(temp, path, true);
                lock (useInstalled) useInstalled.Remove(file);
            }
            finally { File.Delete(temp); }
        }
        finally { gate.Release(); }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (contentLease == null) return;
        contentLease.Dispose();
        contentLease = null;
        ContentLease.Collect(cache);
    }

    // A shared file handle pins all published versions while any process uses a snapshot.
    // An exclusive sweep can therefore also reclaim files left by an interrupted update.
    private sealed class ContentLease : IDisposable
    {
        private FileStream file;
        internal ContentLease(string? directory, bool create)
        {
            if (directory == null || !create && !Directory.Exists(directory)) return;
            if (create) Directory.CreateDirectory(directory);
            if (Directory.EnumerateFiles(directory, "wind-catalog-*.retired").Any()) Collect(directory);
            string path = Path.Combine(directory, ".content-lease");
            for (int attempt = 0; ; attempt++)
                try
                {
                    file = !create && File.Exists(path)
                        ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
                        : new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
                    break;
                }
                catch (UnauthorizedAccessException) when (!create) { return; }
                catch (IOException ex) when (attempt < 100 && (ex.HResult & 0xffff) is 11 or 32 or 33)
                { Thread.Sleep(10); }
        }
        internal FileStream Detach() { var result = file; file = null; return result; }
        public void Dispose() => file?.Dispose();

        internal static void Collect(string directory)
        {
            try
            {
                if (!Directory.EnumerateFiles(directory, "wind-catalog-*.retired").Any()) return;
                using var exclusive = new FileStream(Path.Combine(directory, ".content-lease"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string path in Directory.EnumerateFiles(directory, "*.catalog"))
                {
                    using var input = File.OpenRead(path);
                    foreach (var bundle in AssetMetadata.ReadCatalog(input).Bundles) keep.Add(bundle.Hash);
                }
                foreach (string retired in Directory.EnumerateFiles(directory, "wind-catalog-*.retired"))
                {
                    AssetCatalog old;
                    try
                    {
                        using var input = File.OpenRead(retired);
                        old = AssetMetadata.ReadCatalog(input);
                    }
                    catch (Exception error) when (error is InvalidDataException or ArgumentException)
                    {
                        // Never use a corrupt retired catalog to select files for deletion.
                        File.Delete(retired);
                        continue;
                    }
                    foreach (var bundle in old.Bundles)
                    {
                        AssetMetadata.ValidateHash(bundle.Hash);
                        if (!keep.Contains(bundle.Hash)) File.Delete(Path.Combine(directory, bundle.Hash + ".bundle"));
                    }
                    File.Delete(retired);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            { /* Another snapshot pins the directory, or its committed catalog cannot be read. */ }
        }
    }

    private static Stream? TryOpen(IAssetStorage? storage, string file)
    {
        try { return storage?.OpenRead(file); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }
}
