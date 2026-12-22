#nullable enable annotations
using WindEngine.Assets.Catalog;
using WindEngine.Assets.Storage;
using WindEngine.App;
using WindEngine.Graphics.Rendering;
using WindEngine.Resources.Loading;

namespace WindEngine.Resources
{
    // Resource creation/destruction is confined to the owning application thread (including GPU uploads).
    public sealed partial class ResourceManager : IDisposable
    {
        private readonly ResourcePreloadScheduler scheduler = new();
        public bool BackgroundPreparation { get; set; }

        /// <summary>Shared soft limit for preload work on this manager and its views per application frame.
        /// Defaults to unlimited. Each individual resource upload is indivisible.</summary>
        public TimeSpan PreloadFrameBudget
        {
            get { CheckThread(); return scheduler.Frame.Budget; }
            set { CheckThread(); scheduler.Frame.SetBudget(value); }
        }

        /// <summary>Start a new budget period for a standalone manager. Applications advance it automatically.</summary>
        public void BeginPreloadFrame()
        {
            CheckThread();
            if (OwnerLoop != null) throw new InvalidOperationException("The application owns the preload frame.");
            scheduler.Frame.BeginFrame();
        }

        /// <summary>Effective pressure shared with every resource view. The more severe host or device signal wins.</summary>
        public GraphicsMemoryPressure MemoryPressure
        {
            get { CheckThread(); return scheduler.Frame.Pressure; }
        }

        /// <summary>Set a host pressure floor. Return to Normal to follow the graphics budget alone.</summary>
        public void SetMemoryPressure(GraphicsMemoryPressure pressure)
        {
            CheckThread();
            scheduler.Frame.SetPressure(pressure, fromDevice: false);
        }

        internal void EndPreloadFrame(GraphicsMemoryPressure pressure)
        {
            scheduler.Frame.SetPressure(pressure, fromDevice: true);
            scheduler.Frame.BeginFrame();
        }

        /// <summary>Soft limit for concurrent background reads. A single larger read may run alone.
        /// New views copy this budget. Changing it does not cancel reads in progress.</summary>
        public long BackgroundPreparationBudgetBytes
        {
            get { CheckThread(); return scheduler.BudgetBytes; }
            set
            {
                CheckThread();
                if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value));
                scheduler.BudgetBytes = value;
            }
        }

        /// <summary>Bytes in idle input and output buffers shared by all managers in this process.</summary>
        public static long IdleDecodeBufferBytes => AssetDecodeBuffers.IdleBytes;

        /// <summary>Drop only unused pooled buffers. Returns their combined capacity, without requesting a GC.</summary>
        public static long TrimIdleDecodeBuffers() => AssetDecodeBuffers.TrimIdle(long.MaxValue);

        public ResourcePreparationStatus CapturePreparation()
        {
            CheckThread();
            return scheduler.Capture();
        }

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
            scheduler.SetLevel(DefaultDiagnostics());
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

                additions.Add(descriptor.Id, new ResourceEntry(descriptor.Select(Selection), package));
            }

            foreach (var descriptor in package.Descriptors)
            {
                if (descriptor.Variable) variable.Add(descriptor.Id);
                foreach (var source in descriptor.Variants)
                {
                    if (source.Properties.TryGetValue("atlas", out var page))
                        pages.Add(ResourceId.Resolve(package.Name, page));
                    if (descriptor.Type == "wind.tiled-image")
                        foreach (var tile in source.Dependencies) pages.Add(ResourceId.Resolve(package.Name, tile));
                }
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
            if (!this.entries.TryGetValue(Redirect(id), out ResourceEntry entry))
            {
                throw new KeyNotFoundException($"Resource not declared: {id}");
            }

            ValidateType<T>(entry);
            return new ResourceRef<T>(this, entry, id);
        }

        public bool TryGet<T>(ResourceId id, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ResourceRef<T>? reference) where T : class
        {
            CheckThread();
            if (!this.entries.TryGetValue(Redirect(id), out ResourceEntry entry) || entry.Descriptor.Selected == null)
            {
                reference = null;
                return false;
            }

            ValidateType<T>(entry);
            reference = new ResourceRef<T>(this, entry, id);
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
                if (this.entries.TryGetValue(Redirect(candidate), out var match) && match.Descriptor.Selected != null)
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

        internal ResourceResidency[] CaptureAllResidency()
        {
            CheckThread();
            return packages.Keys.SelectMany(CaptureResidency).ToArray();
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
            if (previousVersions.Count == 0 && exactEntries.Count == 0) return snapshot;
            return snapshot.Concat(previousVersions.Concat(exactEntries.Values)
                .Where(e => e.Package == mounted && e.Leases > 0).Select(ResourceResidency.Capture)).ToArray();
        }

        public ResourceLease<T> Load<T>(ResourceRef<T> reference) where T : class =>
            Load(reference, null);

        internal ResourceLease<T> Load<T>(ResourceRef<T> reference, ResourceId? owner, string? stack = null)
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
            var lease = new ResourceLease<T>(new ResourceRef<T>(this, entry));
            if (scheduler.Level == ResourceDiagnosticsLevel.Detailed)
                TrackLease(entry, lease, owner.HasValue ? ResourceLeaseKind.Dependency : ResourceLeaseKind.Direct,
                    owner, stack ?? LeaseStack());
            return lease;
        }

        /// <summary>Prepares dependencies over successive application loop pumps and returns an owning lease.</summary>
        public Task<ResourceLease<T>> LoadAsync<T>(ResourceRef<T> reference, CancellationToken cancellation = default) where T : class
            => LoadAsync(reference, ResourceLoadPriority.Normal, cancellation);

        public Task<ResourceLease<T>> LoadAsync<T>(ResourceRef<T> reference, ResourceLoadPriority priority,
            CancellationToken cancellation) where T : class =>
            LoadAsync(reference, priority, cancellation, static lease => lease);

        // Transfer ownership before leaving the resource thread, including for callers without a synchronization context.
        internal Task<TResult> LoadAsync<T, TResult>(ResourceRef<T> reference, ResourceLoadPriority priority,
            CancellationToken cancellation, Func<ResourceLease<T>, TResult> accept,
            Action<int, int>? report = null) where T : class
        {
            CheckThread();
            BclCompat.ThrowIfNull(reference);
            CheckPriority(priority);
            if (reference.Manager != this) throw new ArgumentException("Resource belongs to another manager.", nameof(reference));
            if (cancellation.IsCancellationRequested) return Task.FromCanceled<TResult>(cancellation);
            if (reference.Entry.Asset != null)
            {
                var loaded = Load(reference);
                try { return Task.FromResult(accept(loaded)); }
                catch { loaded.Dispose(); throw; }
            }
            // Standalone managers can be used by tools in an explicit loop scope.
            // Game-owned resources always dispatch to their own instance, even on a shared thread.
            var loop = OwnerLoop ?? AppLoop.Current
                ?? throw new InvalidOperationException("Start asynchronous loading on the application loop.");
            var stack = LeaseStack();
            var frame = scheduler.Frame;
            long request = frame.Submit(priority);
            // Once the callback starts, cancellation must not orphan an acquired lease.
            return loop.InvokeAsync<Task<TResult>>(async () =>
            {
                using var preload = BeginPreload(reference, false, priority, cancellation);
                // Stop runs on the owner even when a pending continuation can no longer be pumped.
                using var shutdown = loop.Lifetime.Register(preload.Dispose);
                report?.Invoke(0, preload.TotalCount);
                if (frame.Overtaken(priority, request)) await Task.Yield();
                int reported = 0;
                while (true)
                {
                    cancellation.ThrowIfCancellationRequested();
                    bool done = preload.Advance(TimeSpan.Zero);
                    if (reported != preload.LoadedCount)
                    {
                        reported = preload.LoadedCount;
                        report?.Invoke(reported, preload.TotalCount);
                    }
                    if (done)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        preload.Validate();
                        var lease = Load(reference, null, stack);
                        try { preload.Dispose(); return accept(lease); }
                        catch { lease.Dispose(); throw; }
                    }
                    if (frame.Exhausted || frame.Paused(priority)) await frame.WaitForFrame().WaitAsync(cancellation);
                    else
                    {
                        if (preload.PendingPreparation is Task work) await work.WaitAsync(cancellation);
                        await Task.Yield();
                    }
                }
            }, cancellation).Unwrap().WaitAsync(loop.Lifetime);
        }

        internal void AcquireEntry(ResourceEntry entry, ResourceGroupPreload? caller = null)
        {
            if (entry.Descriptor.Selected == null) throw new KeyNotFoundException($"No matching source for {entry.Descriptor.Id}.");
            if (entry.Loading)
            {
                throw new InvalidDataException($"Cyclic resource dependency at {entry.Descriptor.Id}.");
            }

            if (entry.Asset == null)
            {
                var stats = scheduler.Level == ResourceDiagnosticsLevel.Off ? null : entry.Statistics ??= new(scheduler.Level);
                var start = stats?.Start();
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
                    if (SharedLeaf(entry, loader) is { } shared)
                    {
                        parent.AcquireEntry(shared);
                        entry.SharedSource = shared;
                        entry.Asset = shared.Asset;
                        entry.LoadOrder = ++nextLoadOrder;
                        if (scheduler.Level == ResourceDiagnosticsLevel.Detailed)
                            parent.TrackLease(shared, entry, ResourceLeaseKind.View, stack: LeaseStack());
                        stats?.Loaded(start);
                        entry.Leases++;
                        caller?.Acquired(entry);
                        return;
                    }
                    var plan = entry.Preparation ?? loader.Preparer?.Plan(entry.Package, entry.Descriptor);
                    payload = ReadPayload(entry, loader, plan);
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
                    if (asset is Textures.AssetImage page) page.Statistics = entry.Statistics;
                    scheduler.Complete(entry, caller, null);
                    if (ReferenceEquals(entry.Statistics, stats)) stats?.Loaded(start);
                }
                catch (Exception error)
                {
                    if (stats != null) stats.FailedLoadCount++;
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
            else if (entry.Statistics is { } existing) existing.ReuseCount++;

            entry.Leases++;
            caller?.Acquired(entry);
        }

        private ResourcePayload? ReadPayload(ResourceEntry entry, ResourceLoader loader, ResourcePreparation? plan)
        {
            if (plan != null)
            {
                if (plan.Read == null) return null;
                if (scheduler.Take(entry) is { } prepared) return prepared;
            }

            var stats = entry.Statistics;
            var start = stats?.Start();
            try { return plan == null ? entry.Package.Acquire(entry.Descriptor, loader.Usage) : plan.Read(); }
            finally
            {
                if (stats != null && ReferenceEquals(entry.Statistics, stats))
                {
                    stats.SynchronousReadCount++;
                    if (start.HasValue) stats.TotalSynchronousReadTime += BclCompat.GetElapsedTime(start.Value);
                }
            }
        }

        public void Unmount(string packageName)
        {
            CheckThread();
            if (!closing) EnsureMutable();
            if (!this.packages.TryGetValue(packageName, out IResourcePackage package))
            {
                return;
            }

            ResourceEntry[] owned = AllEntries.Where(e => e.Descriptor.Id.Package == packageName).ToArray();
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

            variable.RemoveWhere(id => id.Package == packageName);
            pages.RemoveWhere(id => id.Package == packageName);
            foreach (var key in exactEntries.Keys.Where(k => k.Item1.Package == packageName).ToArray()) exactEntries.Remove(key);
            this.packages.Remove(packageName);
            if (!Borrows(package)) package.Dispose();
        }

        private void ValidateType<T>(ResourceEntry entry)
            where T : class
        {
            if (!entry.Mounted || !IsMounted(entry))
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
            if (entry.Statistics is { } stats) stats.UnloadCount++;
            entry.Asset = null;
            entry.Loading = true;
            List<Exception> failures = null;
            try
            {
                if (entry.SharedSource != null)
                {
                    var shared = entry.SharedSource;
                    entry.SharedSource = null;
                    parent.ForgetLease(shared, entry);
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

            previousVersions.Remove(entry);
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

        internal static void CheckPriority(ResourceLoadPriority priority)
        {
            if (priority is < ResourceLoadPriority.Background or > ResourceLoadPriority.High)
                throw new ArgumentOutOfRangeException(nameof(priority));
        }

        internal ResourceGroupPreload BeginPreload<T>(ResourceRef<T> reference, bool wholeGroup,
            ResourceLoadPriority priority = ResourceLoadPriority.Normal, CancellationToken cancellation = default) where T : class
        {
            CheckActive();
            CheckPriority(priority);
            ValidateType<T>(reference.Entry);
            var root = reference.Entry;
            if (root.Descriptor.Selected == null) throw new KeyNotFoundException($"No matching source for {root.Descriptor.Id}.");
            var order = ResourceDependencyResolver.GetOrder(this, entries, root, wholeGroup);
            var background = SupportsBackgroundPreparation && BackgroundPreparation;
            var handle = new ResourceGroupPreload(this, root, order, scheduler, background, priority) { Cancellation = cancellation };
            preloads.Add(handle);
            if (order.Length != 0) scheduler.Frame.Add(handle);
            return handle;
        }

        private ResourceEntry? SharedLeaf(ResourceEntry entry, ResourceLoader loader) =>
            parent != null && entry.Preparation == null && loader.CanShareAcrossViews &&
            entry.Descriptor.Dependencies.Count == 0 && !entry.Descriptor.Properties.ContainsKey("atlas") &&
            Borrows(entry.Package) && parent.entries[entry.Descriptor.Id] is { } shared &&
            entry.Descriptor.Selected?.Variant == shared.Descriptor.Selected?.Variant ? shared : null;

        internal bool Schedule(ResourceGroupPreload owner, ResourceEntry entry)
        {
            if (entry.Asset != null || !loaders.TryGet(entry.Descriptor, out var loader)) return true;
            // Pin an already loaded leaf before lookahead can start a second read/upload in this view.
            if (SharedLeaf(entry, loader)?.Asset != null)
            {
                owner.Borrow(entry);
                return true;
            }
            return scheduler.Schedule(owner, entry, loader.Preparer);
        }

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
            if (views.Count != 0 || preloads.Count != 0 || AllEntries.Any(e => e.Leases > 0 || e.Loading))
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
            registrations = null;
            DisposalBatch cleanup = new();
            foreach (var child in views.ToArray()) cleanup.Run(child.Shutdown);
            foreach (var handle in preloads.ToArray()) cleanup.Dispose(handle);
            foreach (ResourceEntry entry in AllEntries.OrderByDescending(entry => entry.LoadOrder).ToArray())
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
