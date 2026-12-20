#nullable enable annotations
using WindEngine.Assets.Catalog;
using WindEngine.Assets.Storage;
using WindEngine.App;
using WindEngine.Resources.Loading;

namespace WindEngine.Resources
{
    // Resource creation/destruction is confined to the owning application thread (including GPU uploads).
    public sealed partial class ResourceManager : IDisposable
    {
        private readonly ResourcePreloadScheduler scheduler = new();
        public bool BackgroundPreparation { get; set; }
        internal bool SupportsBackgroundPreparation { get; }

        private readonly int ownerThread = Environment.CurrentManagedThreadId;
        private readonly Dictionary<string, IResourcePackage> packages = new(StringComparer.Ordinal);
        private readonly Dictionary<ResourceId, ResourceEntry> entries = new();
        private readonly HashSet<ResourceGroupPreload> preloads = new();
        private readonly ResourceLoaderRegistry loaders = new();
        private bool disposed;
        private long nextLoadOrder;
        internal bool IsDisposed => disposed;
        internal AppLoop? OwnerLoop { get; init; }

        public IAssetStorage InstalledAssets { get; }
        private readonly IDisposable? ownedStorage;

        public ResourceManager() : this(null)
        {
        }

        public ResourceManager(Func<string, Stream>? openResourceFile) : this(openResourceFile, false) { }

        public ResourceManager(Func<string, Stream>? openResourceFile, bool workerSafe) : this(openResourceFile, workerSafe, null) { }

        internal ResourceManager(Func<string, Stream>? openResourceFile, bool workerSafe, IAssetStorage? installedAssets,
            bool supportsBackgroundPreparation = true)
        {
            SupportsBackgroundPreparation = BackgroundPreparation = supportsBackgroundPreparation;
            InstalledAssets = installedAssets ?? AssetStorage.OpenInstalled(openResourceFile, workerSafe);
            if (installedAssets == null) ownedStorage = InstalledAssets as IDisposable;
        }

        public Assets.AssetPackage MountAssetCatalog(string package, string logicalName, IAssetStorage? storage = null)
        {
            CheckThread();
            var mounted = new Assets.AssetPackage(package, logicalName, storage ?? InstalledAssets);
            try { Mount(mounted); return mounted; }
            catch { mounted.Dispose(); throw; }
        }

        public void Register<T>(IResourceLoader<T> loader)
            where T : class
        {
            CheckThread();
            EnsureMutable();
            BclCompat.ThrowIfNull(loader);
            loaders.Register(loader);
        }

        public void Mount(IResourcePackage package)
        {
            CheckThread();
            EnsureMutable();
            BclCompat.ThrowIfNull(package);
            if (this.packages.ContainsKey(package.Name))
            {
                throw new InvalidOperationException($"Package already mounted: {package.Name}");
            }

            Dictionary<ResourceId, ResourceEntry> additions = new();
            foreach (ResourceDescriptor descriptor in package.Descriptors)
            {
                if (descriptor.Id.Package != package.Name)
                {
                    throw new InvalidDataException("Descriptor has a different package identity.");
                }

                additions.Add(descriptor.Id, new ResourceEntry(descriptor, package));
            }

            this.packages.Add(package.Name, package);
            foreach (KeyValuePair<ResourceId, ResourceEntry> item in additions)
            {
                this.entries.Add(item.Key, item.Value);
            }
        }

        public ResourceRef<T> Get<T>(ResourceId id)
            where T : class
        {
            CheckThread();
            if (!this.entries.TryGetValue(id, out ResourceEntry entry))
            {
                throw new KeyNotFoundException($"Resource not declared: {id}");
            }

            ValidateType<T>(entry);
            return new ResourceRef<T>(this, entry);
        }

        public bool TryGet<T>(ResourceId id, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ResourceRef<T>? reference) where T : class
        {
            CheckThread();
            if (!this.entries.TryGetValue(id, out ResourceEntry entry))
            {
                reference = null;
                return false;
            }

            ValidateType<T>(entry);
            reference = new ResourceRef<T>(this, entry);
            return true;
        }

        public ResourceRef<T> Get<T>(string id, ResourceScope? scope)
            where T : class
        {
            CheckThread();
            BclCompat.ThrowIfNull(id);
            if (id.Contains(':'))
            {
                return Get<T>(ResourceId.Parse(id));
            }

            BclCompat.ThrowIfNull(scope);
            foreach (string package in scope.Packages)
            {
                ResourceId candidate = new(package, id);
                if (this.entries.ContainsKey(candidate))
                {
                    return Get<T>(candidate);
                }
            }

            throw new KeyNotFoundException($"Resource not declared in scope: {id}");
        }

        public ResourceLease<T> Load<T>(string package, string name) where T : class =>
            Get<T>(new ResourceId(package, name)).Load();

        /// <summary>Returns the mounted catalog without reading bundle data.</summary>
        public AssetCatalog GetAssetCatalog(string package)
        {
            CheckThread();
            return packages[package] is Assets.AssetPackage mounted ? mounted.Catalog
                : throw new InvalidOperationException($"Package {package} has no asset catalog.");
        }

        /// <summary>Snapshot of declared resources. Does not acquire leases or retain asset instances.</summary>
        public ResourceResidency[] CaptureResidency(string package)
        {
            CheckThread();
            if (!packages.TryGetValue(package, out var mounted)) return [];
            var descriptors = mounted.Descriptors;
            var snapshot = new ResourceResidency[descriptors.Count];
            for (int i = 0; i < descriptors.Count; i++)
            {
                snapshot[i] = ResourceResidency.Capture(entries[descriptors[i].Id]);
            }
            return snapshot;
        }

        public ResourceLease<T> Load<T>(ResourceRef<T> reference)
            where T : class
        {
            CheckActive();
            if (!ReferenceEquals(reference.Manager, this))
            {
                throw new ArgumentException("Resource belongs to another manager.");
            }

            ResourceEntry entry = reference.Entry;
            ValidateType<T>(entry);
            AcquireEntry(entry);
            return new ResourceLease<T>(reference);
        }

        /// <summary>Prepares dependencies over successive application loop pumps and returns an owning lease.</summary>
        public Task<ResourceLease<T>> LoadAsync<T>(ResourceRef<T> reference, CancellationToken cancellation = default) where T : class
        {
            CheckThread();
            BclCompat.ThrowIfNull(reference);
            if (reference.Manager != this) throw new ArgumentException("Resource belongs to another manager.", nameof(reference));
            if (cancellation.IsCancellationRequested) return Task.FromCanceled<ResourceLease<T>>(cancellation);
            if (reference.Entry.Asset != null) return Task.FromResult(Load(reference));
            // Standalone managers can be used by tools in an explicit loop scope.
            // Game-owned resources always dispatch to their own instance, even on a shared thread.
            var loop = OwnerLoop ?? AppLoop.Current
                ?? throw new InvalidOperationException("Start asynchronous loading on the application loop.");
            // Once the callback starts, cancellation must not orphan an acquired lease.
            return loop.InvokeAsync<Task<ResourceLease<T>>>(async () =>
            {
                using var preload = reference.BeginPreload();
                // Stop runs on the owner even when a pending continuation can no longer be pumped.
                using var shutdown = loop.Lifetime.Register(preload.Dispose);
                while (true)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (preload.Advance(TimeSpan.Zero))
                    {
                        cancellation.ThrowIfCancellationRequested();
                        var lease = Load(reference);
                        try { preload.Dispose(); return lease; }
                        catch { lease.Dispose(); throw; }
                    }
                    if (preload.PendingPreparation is Task work) await work.WaitAsync(cancellation);
                    await Task.Yield();
                }
            }, cancellation).Unwrap().WaitAsync(loop.Lifetime);
        }

        internal void AcquireEntry(ResourceEntry entry, ResourceGroupPreload? caller = null)
        {
            if (entry.Loading)
            {
                throw new InvalidDataException($"Cyclic resource dependency at {entry.Descriptor.Id}.");
            }

            if (entry.Asset == null)
            {
                entry.Loading = true;
                ResourcePayload payload = null;
                ResourceLoadContext context = new(this, entry.Descriptor);
                object asset = null;
                ResourceLoader loader = null;
                try
                {
                    loader = loaders.Get(entry.Descriptor);
                    // A worker preparation already in progress belongs to this view. Otherwise
                    // reuse the owner's unchanged leaf, pinning it once for the lifetime of this entry.
                    if (parent != null && entry.Preparation == null && loader.CanShareAcrossViews &&
                        entry.Descriptor.Dependencies.Count == 0 && !entry.Descriptor.Properties.ContainsKey("atlas") &&
                        Borrows(entry.Package))
                    {
                        var shared = parent.entries[entry.Descriptor.Id];
                        parent.AcquireEntry(shared);
                        entry.SharedSource = shared;
                        entry.Asset = shared.Asset;
                        entry.LoadOrder = ++nextLoadOrder;
                        entry.Leases++;
                        return;
                    }
                    var plan = entry.Preparation ?? loader.Preparer?.Plan(entry.Package, entry.Descriptor);
                    payload = plan == null ? entry.Package.Acquire(entry.Descriptor, loader.Usage)
                        : scheduler.Take(entry) ?? plan.Read?.Invoke();
                    asset = (plan?.Load ?? loader.Load)(context, payload)
                        ?? throw new InvalidDataException($"Loader returned null: {entry.Descriptor.Id}");
                    if (!loader.AssetType.IsInstanceOfType(asset))
                {
                    object invalid = asset;
                    asset = null;
                    (invalid as IDisposable)?.Dispose();
                    throw new InvalidDataException($"Prepared asset has the wrong type: {entry.Descriptor.Id}");
                }
                if (loader.Usage == ResourcePayloadUsage.Transient)
                    {
                        payload?.Dispose();
                        payload = null;
                    }
                    entry.Asset = asset;
                    entry.Payload = payload;
                    entry.Dependencies = context.Dependencies;
                    entry.Loader = loader;
                    entry.LoadOrder = ++nextLoadOrder;
                    scheduler.Complete(entry, caller, null);
                }
                catch (Exception error)
                {
                    scheduler.Complete(entry, caller, error);
                    List<Exception> failures = null;
                    if (asset != null)
                    {
                        try { loader.Unload(asset); }
                        catch (Exception unload) { (failures ??= []).Add(unload); }
                    }
                    CleanupDependencies(context.Dependencies, payload, ref failures);
                    if (failures != null)
                    {
                        throw new AggregateException(new[] { error }.Concat(failures));
                    }

                    throw;
                }
                finally
                {
                    entry.Preparation = null;
                    entry.Loading = false;
                }
            }

            entry.Leases++;
        }

        public void Unmount(string packageName)
        {
            CheckThread();
            if (!closing) EnsureMutable();
            if (!this.packages.TryGetValue(packageName, out IResourcePackage package))
            {
                return;
            }

            ResourceEntry[] owned = this.entries.Values.Where(e => e.Descriptor.Id.Package == packageName).ToArray();
            if (owned.Any(e => e.Leases > 0 || e.Loading) || preloads.Any(p => p.UsesPackage(package)) ||
                views.Any(v => v.Borrows(package)))
            {
                throw new InvalidOperationException($"Package is still in use: {packageName}");
            }

            scheduler.Drain(package);
            foreach (ResourceEntry entry in owned)
            {
                entry.Preparation = null;
                entry.Mounted = false;
                this.entries.Remove(entry.Descriptor.Id);
            }

            this.packages.Remove(packageName);
            if (!Borrows(package)) package.Dispose();
        }

        private void ValidateType<T>(ResourceEntry entry)
            where T : class
        {
            if (!entry.Mounted)
            {
                throw new InvalidOperationException($"Package unmounted: {entry.Descriptor.Id}");
            }

            if (!loaders.TryGet(entry.Descriptor, out var loader))
            {
                throw new NotSupportedException($"Register a loader for {entry.Descriptor.Type} v{entry.Descriptor.FormatVersion}.");
            }

            if (!typeof(T).IsAssignableFrom(loader.AssetType))
            {
                throw new InvalidCastException($"Resource {entry.Descriptor.Id} is {loader.AssetType.Name}, requested {typeof(T).Name}.");
            }
        }

        internal T Value<T>(ResourceEntry entry)
            where T : class
        {
            CheckThread();
            ValidateType<T>(entry);
            return entry.Asset as T ?? throw new InvalidOperationException($"Resource is not loaded: {entry.Descriptor.Id}. Acquire a resource lease before use.");
        }

        internal void Release(ResourceEntry entry)
        {
            if (disposed || entry.Leases == 0)
            {
                return;
            }

            CheckThread();
            if (--entry.Leases != 0)
            {
                return;
            }

            object asset = entry.Asset;
            entry.Asset = null;
            entry.Loading = true;
            List<Exception> failures = null;
            try
            {
                if (entry.SharedSource != null)
                {
                    var shared = entry.SharedSource;
                    entry.SharedSource = null;
                    parent.Release(shared);
                }
                else entry.Loader.Unload(asset);
            }
            catch (Exception error)
            {
                (failures ??= []).Add(error);
            }
            finally
            {
                CleanupDependencies(entry.Dependencies, entry.Payload, ref failures);
                entry.Payload = null;
                entry.Dependencies = null;
                entry.Loader = null;
                entry.Loading = false;
            }

            TryRetire();

            if (failures != null)
            {
                throw new AggregateException($"Failed to unload {entry.Descriptor.Id}.", failures);
            }
        }

        private static void CleanupDependencies(List<IDisposable> dependencies, ResourcePayload payload, ref List<Exception> failures)
        {
            for (int i = (dependencies?.Count ?? 0) - 1; i >= 0; i--)
            {
                try
                {
                    dependencies[i].Dispose();
                }
                catch (Exception error)
                {
                    (failures ??= []).Add(error);
                }
            }

            dependencies?.Clear();
            try
            {
                payload?.Dispose();
            }
            catch (Exception error)
            {
                (failures ??= []).Add(error);
            }
        }

        internal void CheckThread()
        {
            BclCompat.ThrowIfDisposed(this.disposed, this);
            if (Environment.CurrentManagedThreadId != this.ownerThread)
            {
                throw new InvalidOperationException("Use resources from the owning application thread.");
            }
        }

        internal ResourceGroupPreload BeginPreload<T>(ResourceRef<T> reference, bool wholeGroup) where T : class
        {
            CheckActive();
            ValidateType<T>(reference.Entry);
            var root = reference.Entry;
            var order = ResourceDependencyResolver.GetOrder(this, entries, root, wholeGroup);
            var background = SupportsBackgroundPreparation && BackgroundPreparation;
            var handle = new ResourceGroupPreload(this, root.Package, order, scheduler, background);
            preloads.Add(handle);
            return handle;
        }

        internal bool Schedule(ResourceGroupPreload owner, ResourceEntry entry) =>
            !loaders.TryGet(entry.Descriptor, out var loader) || scheduler.Schedule(owner, entry, loader.Preparer);

        internal void Forget(ResourceGroupPreload handle)
        {
            preloads.Remove(handle);
            TryRetire();
        }

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            CheckThread();
            if (views.Count != 0 || preloads.Count != 0 || this.entries.Values.Any(e => e.Leases > 0 || e.Loading))
            {
                throw new InvalidOperationException("Release resource leases before disposing the manager.");
            }

            closing = true;
            DisposalBatch cleanup = new();
            foreach (string package in this.packages.Keys.ToArray())
            {
                cleanup.Run(() => Unmount(package));
            }

            cleanup.Dispose(ownedStorage);
            cleanup.Dispose(viewLifetime);
            parent?.views.Remove(this);
            this.disposed = true;
            cleanup.ThrowIfFailed("Resource package cleanup failed.");
        }

        // App owns the manager. Shutdown invalidates outstanding leases even if user cleanup failed.
        internal void Shutdown()
        {
            if (disposed)
            {
                return;
            }

            CheckThread();
            closing = true;
            DisposalBatch cleanup = new();
            foreach (var child in views.ToArray()) cleanup.Run(child.Shutdown);
            foreach (var handle in preloads.ToArray()) cleanup.Dispose(handle);
            foreach (ResourceEntry entry in entries.Values.OrderByDescending(entry => entry.LoadOrder).ToArray())
            {
                if (entry.Asset != null)
                {
                    entry.Leases = 1;
                    cleanup.Run(() => Release(entry));
                }
            }

            cleanup.Run(Dispose);
            cleanup.ThrowIfFailed("Resource shutdown failed.");
        }
    }
}
