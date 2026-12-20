#nullable enable annotations
using WindEngine.Assets.Catalog;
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
    private readonly IReadOnlyDictionary<string, AssetDelivery>? imports;
    private readonly SemaphoreSlim[] gates = Enumerable.Range(0, 8).Select(_ => new SemaphoreSlim(1)).ToArray();
    public bool WorkerSafe => install == null || install.WorkerSafe;
    public AssetCatalog Catalog { get; }

    private AssetDelivery(string package, string name, byte[] data, IAssetStorage? install, string? cache, HttpClient? http, Uri? remote, IReadOnlyDictionary<string, AssetDelivery>? imports)
    {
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

    public static async Task<AssetDelivery> OpenAsync(string package, string catalogName, IAssetStorage? install, string? cacheDirectory,
        AssetNetworkPolicy policy, HttpClient? client = null, Uri? remoteDirectory = null, CancellationToken cancellation = default, IEnumerable<AssetDelivery>? importedPackages = null)
    {
        LooseAssetStorage.ValidateName(catalogName);
        if (!catalogName.EndsWith(".catalog", StringComparison.Ordinal)) throw new ArgumentException("Expected a catalog file.");
        bool network = policy != AssetNetworkPolicy.Offline;
        if (!BclCompat.IsEnumDefined(policy) || network && (client == null || remoteDirectory == null || !remoteDirectory.IsAbsoluteUri ||
            !remoteDirectory.AbsolutePath.EndsWith('/') || string.IsNullOrEmpty(cacheDirectory)))
            throw new ArgumentException("Online asset delivery requires a client, remote directory and cache.");
        cancellation.ThrowIfCancellationRequested();
        int openingThread = Environment.CurrentManagedThreadId;
        using var lease = new ContentLease(cacheDirectory, network);
        string path = cacheDirectory == null ? null : Path.Combine(cacheDirectory, catalogName);
        bool fetched = policy == AssetNetworkPolicy.CheckForUpdates;
        byte[] catalog;
        if (!fetched && File.Exists(path))
        {
            using var cached = LooseAssetStorage.OpenFile(path);
            using var memory = new MemoryStream();
            if (install is { WorkerSafe: false } && SynchronizationContext.Current == null) cached.CopyTo(memory);
            else await cached.CopyToAsync(memory, cancellation);
            catalog = memory.ToArray();
        }
        else if (!fetched && TryOpen(install, catalogName) is Stream input)
        {
            using (input)
            using (var memory = new MemoryStream())
            {
                if (install.WorkerSafe) await input.CopyToAsync(memory, cancellation);
                else input.CopyTo(memory);
                catalog = memory.ToArray();
            }
        }
        else
        {
            if (!network) throw new FileNotFoundException("No offline asset catalog.", catalogName);
            catalog = await client.GetByteArrayAsync(new Uri(remoteDirectory, catalogName), cancellation);
            fetched = true;
        }
        if (install is { WorkerSafe: false } && openingThread != Environment.CurrentManagedThreadId)
            throw new InvalidOperationException("Open a thread-affine installation on its application synchronization context.");
        var snapshot = new AssetDelivery(package, catalogName, catalog, install, cacheDirectory, network ? client : null, remoteDirectory,
            importedPackages?.ToDictionary(snapshot => snapshot.Catalog.Package, StringComparer.Ordinal));
        await snapshot.PrepareAsync(snapshot.Catalog.Startup, cancellation).ConfigureAwait(false);
        if (fetched || network && !File.Exists(path))
        {
            Directory.CreateDirectory(cacheDirectory);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllBytesAsync(temp, catalog, cancellation).ConfigureAwait(false);
                // Record only previously published hashes as deletion candidates.
                if (File.Exists(path)) File.Copy(path, Path.Combine(cacheDirectory, "wind-catalog-" + Guid.NewGuid().ToString("N") + ".retired"));
                BclCompat.MoveFile(temp, path, true);
            }
            finally { File.Delete(temp); }
        }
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

    public Task PrepareAsync(IEnumerable<string> requested, CancellationToken cancellation = default)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        var closure = AssetBundleGraph.Closure(this, requested, package => package.graph,
            (package, name) => package.imports?.GetValueOrDefault(name));
        var physical = closure.DistinctBy(item => (item.Package, item.Bundle.Hash)).ToArray();
        var pending = new List<(AssetDelivery Package, AssetBundleInfo Bundle, bool Installed)>();
        foreach (var item in physical)
        {
            cancellation.ThrowIfCancellationRequested();
            bool installed = false;
            if (!item.Package.WorkerSafe)
            {
                item.Package.CheckInstallThread();
                string file = item.Bundle.Hash + ".bundle";
                string cached = item.Package.cache == null ? null : Path.Combine(item.Package.cache, file);
                installed = item.Package.HasInstalledBundle(file, item.Bundle, cancellation);
                if (installed && !File.Exists(cached)) continue;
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

    private async ValueTask EnsureAsync(AssetBundleInfo bundle, bool installed, CancellationToken cancellation)
    {
        var gate = gates[(StringComparer.Ordinal.GetHashCode(bundle.Hash) & int.MaxValue) % gates.Length];
        await gate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            string file = bundle.Hash + ".bundle";
            string path = cache == null ? null : Path.Combine(cache, file);
            // Compare only against the hash of the requested snapshot (including imports).
            // Never modify the installation or retire a different version during repair.
            bool cached = File.Exists(path);
            if (cached)
            {
                using var input = LooseAssetStorage.OpenFile(path);
                if (MatchesBundle(input, bundle, cancellation))
                {
                    lock (useInstalled) useInstalled.Remove(file);
                    return;
                }
            }
            if (installed || WorkerSafe && HasInstalledBundle(file, bundle, cancellation))
            {
                lock (useInstalled) useInstalled.Add(file);
                return;
            }
            if (cached && http == null) throw new InvalidDataException($"Cached bundle checksum failed: {file}");
            if (http == null) throw new FileNotFoundException("Bundle unavailable offline.", file);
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
                    using var input = File.OpenRead(retired);
                    foreach (var bundle in AssetMetadata.ReadCatalog(input).Bundles)
                    {
                        AssetMetadata.ValidateHash(bundle.Hash);
                        if (!keep.Contains(bundle.Hash)) File.Delete(Path.Combine(directory, bundle.Hash + ".bundle"));
                    }
                    input.Close();
                    File.Delete(retired);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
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
