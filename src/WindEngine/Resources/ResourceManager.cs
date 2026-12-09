namespace WindEngine
{
    // Resource creation/destruction is confined to the owning application thread (including GPU uploads).
    public sealed class ResourceManager : IDisposable
    {
        private Assets.TexturePreparationLane[] lanes;
        // Each reservation captures this setting when it is created.
        public bool BackgroundTexturePreparation { get; set; }
        internal bool SupportsBackgroundTexturePreparation { get; }
        internal Assets.TexturePreparationLane[] PreparationLanes =>
            lanes ??= [new(), new()];

        internal ImageResourceLoader ImageLoader(ResourceEntry entry) =>
            loaders.TryGetValue((entry.Descriptor.Type, entry.Descriptor.FormatVersion), out var loader) ? loader.ImageLoader : null;

        private readonly int ownerThread = Environment.CurrentManagedThreadId;
        private readonly Dictionary<string, IResourcePackage> packages = new(StringComparer.Ordinal);
        private readonly Dictionary<ResourceId, ResourceEntry> entries = new();
        private readonly HashSet<ResourceGroupPreload> preloads = new();
        private readonly Dictionary<(string, int), Loader> loaders = new();
        private bool disposed;
        private long nextLoadOrder;
        internal bool IsDisposed => disposed;

        private readonly Func<string, Stream> openResourceFile;

        private readonly Assets.IAssetStorage assetStorage;
        public Assets.IAssetStorage InstalledAssets => assetStorage;
        private readonly Assets.ContentArchive portable;

        public ResourceManager() : this(null)
        {
        }

        public ResourceManager(Func<string, Stream> openResourceFile) : this(openResourceFile, false) { }

        public ResourceManager(Func<string, Stream> openResourceFile, bool workerSafe) : this(openResourceFile, workerSafe, null) { }

        internal ResourceManager(Func<string, Stream> openResourceFile, bool workerSafe, Assets.IAssetStorage installedAssets,
            bool supportsBackgroundTexturePreparation = true)
        {
            SupportsBackgroundTexturePreparation = BackgroundTexturePreparation = supportsBackgroundTexturePreparation;
            this.openResourceFile = openResourceFile ?? OpenApplicationFile;
            if (installedAssets != null)
            {
                assetStorage = installedAssets;
                return;
            }
            if (openResourceFile == null)
            {
                var path = FindApplicationFile("Game.content");
                if (File.Exists(path)) portable = new Assets.ContentArchive(path);
            }
            assetStorage = (Assets.IAssetStorage)portable ?? new Assets.LooseAssetStorage(name => this.openResourceFile("wind-assets/" + name)) { WorkerSafe = openResourceFile == null || workerSafe };
        }

        private static Stream OpenApplicationFile(string path) => Assets.LooseAssetStorage.OpenFile(FindApplicationFile(path));

        private static string FindApplicationFile(string path)
        {
            string file = Path.Combine(AppContext.BaseDirectory, path);
            // A self-extracting single-file app has its base directory in the extraction cache.
            // Its external resources are deployed next to the executable.
            if (!File.Exists(file) && Environment.ProcessPath is string executable)
            {
                string alongsideExecutable = Path.Combine(Path.GetDirectoryName(executable)!, path);
                if (File.Exists(alongsideExecutable)) file = alongsideExecutable;
            }
            return file;
        }

        public Assets.AssetPackage MountAssetCatalog(string package, string logicalName, Assets.IAssetStorage storage = null)
        {
            CheckThread();
            var mounted = new Assets.AssetPackage(package, logicalName, storage ?? assetStorage);
            try { Mount(mounted); return mounted; }
            catch { mounted.Dispose(); throw; }
        }

        public void Register<T>(IResourceLoader<T> loader)
            where T : class
        {
            CheckThread();
            ArgumentNullException.ThrowIfNull(loader);
            this.loaders.Add((loader.Type, loader.FormatVersion), new Loader(typeof(T), loader as ImageResourceLoader,
                loader.UsesTransientPayload, (context, payload) => loader.Load(context, payload), asset => loader.Unload((T)asset)));
        }

        public void Mount(IResourcePackage package)
        {
            CheckThread();
            ArgumentNullException.ThrowIfNull(package);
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

        internal bool TryGet<T>(ResourceId id, out ResourceRef<T> reference) where T : class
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

        public ResourceRef<T> Get<T>(string id, ResourceScope scope)
            where T : class
        {
            CheckThread();
            ArgumentNullException.ThrowIfNull(id);
            if (id.Contains(':'))
            {
                return Get<T>(ResourceId.Parse(id));
            }

            ArgumentNullException.ThrowIfNull(scope);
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

        public ResourceLease<T> Load<T>(ResourceRef<T> reference)
            where T : class
        {
            CheckThread();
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
            ArgumentNullException.ThrowIfNull(reference);
            if (reference.Manager != this) throw new ArgumentException("Resource belongs to another manager.", nameof(reference));
            if (cancellation.IsCancellationRequested) return Task.FromCanceled<ResourceLease<T>>(cancellation);
            if (reference.Entry.Asset != null) return Task.FromResult(Load(reference));
            if (SynchronizationContext.Current is not AppSynchronizationContext context)
                throw new InvalidOperationException("Start asynchronous loading on the application loop.");

            var loop = context.Loop;
            return loop.InvokeAsync<ResourceLease<T>>(async () =>
            {
                using var preload = reference.BeginPreload();
                // Stop runs on the owner even when a pending continuation can no longer be pumped.
                using var shutdown = loop.Lifetime.Register(preload.Dispose);
                while (true)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (preload.Advance(TimeSpan.Zero)) return Load(reference);
                    if (preload.PendingPreparation is Task work) await work.WaitAsync(cancellation);
                    await Task.Yield();
                }
            }, cancellation);
        }

        internal void AcquireEntry(ResourceEntry entry, ResourcePayload prepared = null)
        {
            if (entry.Loading)
            {
                throw new InvalidDataException($"Cyclic resource dependency at {entry.Descriptor.Id}.");
            }

            if (entry.Asset == null)
            {
                entry.Loading = true;
                ResourcePayload payload = null;
                ResourceLoadContext context = new(this, entry.Descriptor) { Package = entry.Package as Assets.AssetPackage };
                try
                {
                    // Mount already indexed this exact descriptor from the package's read-only manifest.
                    Loader loader = this.loaders[(entry.Descriptor.Type, entry.Descriptor.FormatVersion)];
                    payload = prepared ?? (entry.Package is Assets.AssetPackage package
                        ? package.Acquire(entry.Descriptor, loader.ImageLoader, loader.UsesTransientPayload) : entry.Package.Acquire(entry.Descriptor));
                    object asset = loader.Load(context, payload) ?? throw new InvalidDataException($"Loader returned null: {entry.Descriptor.Id}");
                    if (loader.UsesTransientPayload && entry.Package is Assets.AssetPackage) payload.ReleaseBytes();
                    entry.Asset = asset;
                    entry.Payload = payload;
                    entry.Dependencies = context.Dependencies;
                    entry.Loader = loader;
                    entry.LoadOrder = ++nextLoadOrder;
                }
                catch (Exception error)
                {
                    List<Exception> failures = new();
                    CleanupDependencies(context.Dependencies, payload, failures);
                    if (failures.Count > 0)
                    {
                        throw new AggregateException(new[] { error }.Concat(failures));
                    }

                    throw;
                }
                finally
                {
                    entry.Loading = false;
                }
            }

            else prepared?.Dispose();

            entry.Leases++;
        }

        public void Unmount(string packageName)
        {
            CheckThread();
            if (!this.packages.TryGetValue(packageName, out IResourcePackage package))
            {
                return;
            }

            ResourceEntry[] owned = this.entries.Values.Where(e => e.Descriptor.Id.Package == packageName).ToArray();
            if (owned.Any(e => e.Leases > 0 || e.Loading) || preloads.Any(p => p.UsesPackage(package)))
            {
                throw new InvalidOperationException($"Package is still in use: {packageName}");
            }

            if (lanes != null) foreach (var lane in lanes) lane.FinishPackage(package);
            foreach (ResourceEntry entry in owned)
            {
                entry.Mounted = false;
                this.entries.Remove(entry.Descriptor.Id);
            }

            this.packages.Remove(packageName);
            package.Dispose();
        }

        private void ValidateType<T>(ResourceEntry entry)
            where T : class
        {
            if (!entry.Mounted)
            {
                throw new InvalidOperationException($"Package unmounted: {entry.Descriptor.Id}");
            }

            if (!this.loaders.TryGetValue((entry.Descriptor.Type, entry.Descriptor.FormatVersion), out Loader loader))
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
            List<Exception> failures = new();
            try
            {
                entry.Loader.Unload(asset);
            }
            catch (Exception error)
            {
                failures.Add(error);
            }
            finally
            {
                CleanupDependencies(entry.Dependencies, entry.Payload, failures);
                entry.Payload = null;
                entry.Loading = false;
            }

            if (failures.Count > 0)
            {
                throw new AggregateException($"Failed to unload {entry.Descriptor.Id}.", failures);
            }
        }

        private static void CleanupDependencies(List<IDisposable> dependencies, ResourcePayload payload, List<Exception> failures)
        {
            for (int i = (dependencies?.Count ?? 0) - 1; i >= 0; i--)
            {
                try
                {
                    dependencies[i].Dispose();
                }
                catch (Exception error)
                {
                    failures.Add(error);
                }
            }

            dependencies?.Clear();
            try
            {
                payload?.Dispose();
            }
            catch (Exception error)
            {
                failures.Add(error);
            }
        }

        internal void CheckThread()
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            if (Environment.CurrentManagedThreadId != this.ownerThread)
            {
                throw new InvalidOperationException("Use resources from the owning application thread.");
            }
        }

        internal ResourceGroupPreload BeginPreload<T>(ResourceRef<T> reference, bool wholeGroup) where T : class
        {
            CheckThread();
            ValidateType<T>(reference.Entry);
            var handle = new ResourceGroupPreload(this, reference.Entry, wholeGroup);
            preloads.Add(handle);
            return handle;
        }

        internal ResourceEntry[] GetPreloadOrder(ResourceEntry root, bool wholeGroup)
        {
            List<ResourceEntry> order = [];
            HashSet<ResourceId> visited = [], active = [];
            void Visit(ResourceEntry entry)
            {
                var id = entry.Descriptor.Id;
                if (visited.Contains(id)) return;
                if (!active.Add(id)) throw new InvalidDataException($"Cyclic preload dependency at {id}.");
                if (entry.Package is Assets.AssetPackage package)
                    foreach (string address in package.Dependencies(id.Name))
                        Visit(entries[address.Contains(':') ? ResourceId.Parse(address) : new ResourceId(id.Package, address)]);
                active.Remove(id);
                visited.Add(id);
                order.Add(entry);
            }
            if (wholeGroup)
                foreach (var descriptor in ((Assets.AssetPackage)root.Package).Group(root.Descriptor.Group)) Visit(entries[descriptor.Id]);
            else Visit(root);
            return order.ToArray();
        }

        internal void Forget(ResourceGroupPreload handle) => preloads.Remove(handle);

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            CheckThread();
            if (preloads.Count != 0 || this.entries.Values.Any(e => e.Leases > 0))
            {
                throw new InvalidOperationException("Release resource leases before disposing the manager.");
            }

            DisposalBatch cleanup = new();
            foreach (string package in this.packages.Keys.ToArray())
            {
                cleanup.Run(() => Unmount(package));
            }

            if (lanes != null) foreach (var lane in lanes) cleanup.Dispose(lane);
            cleanup.Dispose(portable);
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
            DisposalBatch cleanup = new();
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

        internal sealed record Loader(Type AssetType, ImageResourceLoader ImageLoader, bool UsesTransientPayload,
            Func<ResourceLoadContext, ResourcePayload, object> Load, Action<object> Unload);
        internal sealed class ResourceEntry(ResourceDescriptor descriptor, IResourcePackage package)
        {
            internal ResourceDescriptor Descriptor { get; } = descriptor;
            internal IResourcePackage Package { get; } = package;

            internal object Asset;
            internal ResourcePayload Payload;
            internal List<IDisposable> Dependencies;
            internal Loader Loader;
            internal int Leases;
            internal long LoadOrder;
            internal bool Loading;
            internal bool Mounted = true;
        }
    }

    public sealed class ResourceRef<T>
        where T : class
    {
        internal ResourceManager Manager { get; }
        internal ResourceManager.ResourceEntry Entry { get; }

        internal ResourceRef(ResourceManager manager, ResourceManager.ResourceEntry entry)
        {
            Manager = manager;
            Entry = entry;
        }

        public ResourceId Id => Entry.Descriptor.Id;
        public string Group => Entry.Descriptor.Group;
        public string Bundle => Entry.Package is Assets.AssetPackage package ? package.GetBundle(Id.Name) : Group;
        public T Value => Manager.Value<T>(Entry);

        public ResourceLease<T> Load() => Manager.Load(this);
        public Task<ResourceLease<T>> LoadAsync(CancellationToken cancellation = default) => Manager.LoadAsync(this, cancellation);
        public ResourceGroupPreload BeginGroupPreload() => Manager.BeginPreload(this, wholeGroup: true);
        public ResourceGroupPreload BeginPreload() => Manager.BeginPreload(this, wholeGroup: false);
    }

    // A reservation pins the physical group across frames. Load the typed resource before releasing it.
    public sealed class ResourceGroupPreload : IDisposable
    {
        private ResourceManager manager;
        private IResourcePackage Package { get; }
        internal bool UsesPackage(IResourcePackage package) =>
            ReferenceEquals(Package, package) || (order != null && Array.Exists(order, e => ReferenceEquals(e.Package, package)));

        private readonly ResourceManager.ResourceEntry[] order;
        private int acquired, inspected;

        private void Schedule()
        {
            long reserved = 0;
            foreach (var lane in lanes) if (lane.Busy) reserved += lane.ReservedBytes;
            foreach (var lane in lanes)
            {
                if (lane.Busy) continue;
                while (inspected < Math.Min(order.Length, acquired + 8))
                {
                    int index = inspected++;
                    var entry = order[index];
                    if (entry.Asset == null && entry.Package is Assets.AssetPackage package &&
                        entry.Descriptor.Type == "wind.image" && !entry.Descriptor.Properties.ContainsKey("atlas") &&
                        manager.ImageLoader(entry) is {} loader)
                    {
                        if (lane.Start(this, index, package, entry.Descriptor, loader, reserved, out bool deferred))
                        {
                            reserved += lane.ReservedBytes;
                            break;
                        }
                        if (deferred) { inspected--; return; }
                    }
                }
            }
        }

        private Assets.TexturePreparationLane[] lanes;

        internal ResourceGroupPreload(ResourceManager manager, ResourceManager.ResourceEntry root, bool wholeGroup)
        {
            this.manager = manager;
            Package = root.Package;
            if (Package is Assets.AssetPackage)
            {
                order = manager.GetPreloadOrder(root, wholeGroup);
                if (manager.SupportsBackgroundTexturePreparation && manager.BackgroundTexturePreparation) lanes = manager.PreparationLanes;
            }
        }

        internal Task PendingPreparation
        {
            get
            {
                if (lanes != null)
                    foreach (var lane in lanes)
                        if (lane.Owner == this && lane.Index == acquired) return lane.Completion;
                return null;
            }
        }

        // One driver operation can exceed the budget. Zero attempts at most one entry;
        // it never waits for CPU work already running on another thread.
        public bool Advance(TimeSpan budget)
        {
            ObjectDisposedException.ThrowIf(manager == null, this);
            manager.CheckThread();
            ArgumentOutOfRangeException.ThrowIfLessThan(budget, TimeSpan.Zero);
            if (order == null) return true;
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            while (acquired < order.Length)
            {
                ResourcePayload prepared = null;
                if (lanes != null)
                {
                    Schedule();
                    foreach (var lane in lanes)
                        if (lane.Owner == this && lane.Index == acquired)
                        {
                            if (!lane.Ready(budget - System.Diagnostics.Stopwatch.GetElapsedTime(start))) return false;
                            prepared = lane.Take();
                            break;
                        }
                }
                var entry = order[acquired];
                if (lanes != null && prepared == null && inspected <= acquired && entry.Asset == null &&
                    entry.Descriptor.Type == "wind.image" && entry.Package is Assets.AssetPackage package &&
                    manager.ImageLoader(entry) != null && Assets.TexturePreparationLane.Eligible(package, entry.Descriptor, out _, out _))
                {
                    bool retired = false;
                    foreach (var lane in lanes)
                        if (lane.FinishDiscard(budget - System.Diagnostics.Stopwatch.GetElapsedTime(start)))
                        { retired = true; break; }
                    if (retired) continue;
                    // A different reservation may keep its prepared result indefinitely.
                    bool heldByOther = false;
                    foreach (var lane in lanes) heldByOther |= lane.Owner != null && lane.Owner != this;
                    if (!heldByOther) return false;
                }
                manager.AcquireEntry(entry, prepared);
                acquired++;
                inspected = Math.Max(inspected, acquired);
                if (System.Diagnostics.Stopwatch.GetElapsedTime(start) >= budget) break;
            }
            if (lanes != null) Schedule();
            return acquired == order.Length;
        }

        public void Dispose()
        {
            if (manager == null) return;
            manager.CheckThread();
            var cleanup = new DisposalBatch();
            if (lanes != null)
                foreach (var lane in lanes) if (lane.Owner == this) lane.Discard();
            while (acquired > 0)
            {
                var entry = order[--acquired];
                cleanup.Run(() => manager.Release(entry));
            }
            manager.Forget(this);
            manager = null;
            cleanup.ThrowIfFailed("Failed to release asset preload.");
        }
    }

    public sealed class ResourceLease<T> : IDisposable where T : class
    {
        private ResourceRef<T> reference;
        internal ResourceLease(ResourceRef<T> reference) => this.reference = reference;
        public T Value => (this.reference ?? throw new ObjectDisposedException(nameof(ResourceLease<T>))).Value;

        public void Dispose()
        {
            if (this.reference == null)
            {
                return;
            }

            if (!this.reference.Manager.IsDisposed)
            {
                this.reference.Manager.CheckThread();
            }

            ResourceRef<T> old = this.reference;
            this.reference = null;
            old.Manager.Release(old.Entry);
        }
    }

    public sealed class ResourceLoadContext
    {
        internal Assets.AssetPackage Package { get; init; }
        public ResourceManager Resources { get; }
        public ResourceDescriptor Descriptor { get; }
        internal List<IDisposable> Dependencies { get; private set; }

        internal ResourceLoadContext(ResourceManager resources, ResourceDescriptor descriptor)
        {
            Resources = resources;
            Descriptor = descriptor;
        }

        public T Require<T>(ResourceId id)
            where T : class
        {
            ResourceLease<T> lease = Resources.Get<T>(id).Load();
            (Dependencies ??= new()).Add(lease);
            return lease.Value;
        }
    }
}
