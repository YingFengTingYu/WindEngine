using WindEngine.Resources;

namespace WindEngine.ResourcePacks
{

    /// <summary>Selected by the host, never read from the player manifest. A null mod factory forbids code.</summary>
    public sealed record PackOptions
    {
        public bool AllowResourcePacks { get; init; }
        public bool AllowModPrivateAssets { get; init; }
        public bool AllowModOverrides { get; init; }
        public bool AllowHotSwap { get; init; }
        public PackLimits Limits { get; init; } = new();
        public string? CacheDirectory { get; init; }
        public Func<ModContent, IDisposable>? StartMod { get; init; }
        public Func<PackManifest, bool>? Accept { get; init; }
    }

    /// <summary>Only the host sees this object. Expose game operations or handles, not the resolver, to guest code.</summary>
    public sealed class ModContent
    {
        private readonly ResourceView view;
        private readonly HashSet<string> access;
        public string Id { get; }
        public string Entry { get; }
        public IReadOnlyDictionary<string, byte[]> Files { get; }
        internal ModContent(PackArchive pack, ResourceView view)
        {
            this.view = view;
            Id = pack.Manifest.Id;
            Files = pack.Code;
            Entry = pack.Manifest.Code[0];
            access = new(pack.Manifest.Dependencies.Select(d => d.Id), StringComparer.Ordinal) { Id };
        }

        public ResourceRef<T> Get<T>(string address) where T : class
        {
            var id = ResourceId.Resolve(Id, address);
            if (!access.Contains(id.Package))
            {
                throw new InvalidDataException($"Not a declared import: {address}");
            }

            return view.GetExact<T>(id);
        }
    }

    /// <summary>One explicit, high-to-low priority selection. Prepare on a worker, apply on the resource owner thread.</summary>
    public sealed class PackSelection : IDisposable
    {
        internal readonly ResourcePackManager Manager;
        internal readonly List<PackArchive> Packs = [];
        internal readonly List<PackArchive> Order = [];
        internal bool Consumed;
        internal PackSelection(ResourcePackManager manager) => Manager = manager;
        internal void ReleaseArchives()
        {
            var batch = new DisposalBatch();
            foreach (var pack in Packs)
            {
                batch.Dispose(pack);
            }

            Packs.Clear();
            Order.Clear();
            batch.ThrowIfFailed();
        }
        public void Dispose()
        {
            if (!Consumed)
            {
                ReleaseArchives();
            }

            Consumed = true;
        }
    }

    public sealed class ResourcePackManager : IDisposable
    {
        private sealed class Storage(PackSelection selection) : IDisposable
        {
            public void Dispose() => selection.ReleaseArchives();
        }

        private readonly ResourceManager resources;
        private readonly GameProfile profile;
        private readonly PackOptions options;
        private readonly ResourceBindings bindings;
        private List<IDisposable> sessions = [];
        private Dictionary<ResourceId, List<ResourceId>> chains = [];
        private bool initialized, applying, disposed;

        public ResourcePackManager(ResourceManager resources, GameProfile trustedProfile, PackOptions options)
        {
            this.resources = resources;
            profile = GameProfile.Parse(trustedProfile.ToJson());
            this.options = options ?? throw new ArgumentNullException(nameof(options));
            bindings = new(resources.CreateView());
        }

        public ResourceView? Current => bindings.Current;
        public ResourceHandle<T> Bind<T>(ResourceId id) where T : class => bindings.Bind<T>(id);
        public IReadOnlyList<ResourceId> GetOverrideChain(ResourceId id) =>
            chains.TryGetValue(id, out var chain) ? chain.AsReadOnly() : [id];

        public Task<PackSelection> PrepareAsync(IEnumerable<string> paths, CancellationToken cancellation = default)
        {
            var snapshot = paths.Select(Path.GetFullPath).ToArray();
            return Task.Run(() => Prepare(snapshot, cancellation), cancellation);
        }

        public PackSelection Prepare(IEnumerable<string> paths, CancellationToken cancellation = default)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var result = new PackSelection(this);
            try
            {
                var byName = new Dictionary<string, PackArchive>(StringComparer.Ordinal);
                foreach (string path in paths)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var ext = Path.GetExtension(path).ToLowerInvariant();
                    if (!(ext == ".wpack" && options.AllowResourcePacks || ext == ".wmod" && options.StartMod != null))
                    {
                        throw new InvalidDataException($"Package type disabled: {ext}");
                    }

                    var pack = new PackArchive(path, profile, options.Limits, cancellation, options.CacheDirectory ?? Path.GetTempPath());
                    result.Packs.Add(pack);
                    var manifest = pack.Manifest;
                    if (!byName.TryAdd(manifest.Id, pack) || options.Accept?.Invoke(PackManifest.Parse(manifest.ToJson())) == false)
                    {
                        throw new InvalidDataException($"Duplicate or rejected package: {manifest.Id}");
                    }

                    if (manifest.IsMod && manifest.AllAssets.Any(item =>
                                        item.Target == null ? !options.AllowModPrivateAssets : !options.AllowModOverrides))
                    {
                        throw new InvalidDataException($"Mod asset access denied: {manifest.Id}");
                    }
                }
                var visited = new HashSet<string>(StringComparer.Ordinal);
                var active = new HashSet<string>(StringComparer.Ordinal);
                void Visit(PackArchive pack)
                {
                    var id = pack.Manifest.Id;
                    if (visited.Contains(id))
                    {
                        return;
                    }

                    if (!active.Add(id) || active.Count > options.Limits.MaxDepth)
                    {
                        throw new InvalidDataException($"Cyclic or excessive package dependencies: {id}");
                    }

                    foreach (var dep in pack.Manifest.Dependencies)
                    {
                        if (!byName.TryGetValue(dep.Id, out var other) ||
                            Version.Parse(other.Manifest.Version) < Version.Parse(dep.MinimumVersion))
                        {
                            throw new InvalidDataException($"{id} requires {dep.Id} >= {dep.MinimumVersion}");
                        }

                        Visit(other);
                    }
                    active.Remove(id);
                    visited.Add(id);
                    result.Order.Add(pack);
                }
                foreach (var pack in result.Packs)
                {
                    Visit(pack);
                }

                ValidateDependencies(result, options.Limits.MaxDepth);
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }

        private static void ValidateDependencies(PackSelection selection, int maxDepth)
        {
            var all = new Dictionary<ResourceId, ResourceDescriptor>();
            var access = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var pack in selection.Packs)
            {
                var id = pack.Manifest.Id;
                access.Add(id, new(pack.Manifest.Dependencies.Select(d => d.Id), StringComparer.Ordinal) { id });
                if (pack.Assets != null)
                {
                    foreach (var d in pack.Assets.Descriptors)
                    {
                        all.Add(d.Id, d);
                    }
                }
            }
            var depths = new Dictionary<ResourceId, int>();
            var visiting = new HashSet<ResourceId>();
            int Visit(ResourceId id)
            {
                if (depths.TryGetValue(id, out var depth))
                {
                    return depth;
                }

                if (!visiting.Add(id) || visiting.Count > maxDepth || !all.TryGetValue(id, out var item))
                {
                    throw new InvalidDataException($"Invalid dependency graph at {id}");
                }

                depth = 1;
                foreach (var address in item.Dependencies)
                {
                    var child = ResourceId.Resolve(id.Package, address);
                    if (!access[id.Package].Contains(child.Package))
                    {
                        throw new InvalidDataException($"Undeclared import: {child}");
                    }

                    depth = Math.Max(depth, 1 + Visit(child));
                    if (depth > maxDepth)
                    {
                        throw new InvalidDataException($"Dependency chain too deep: {id}");
                    }
                }
                visiting.Remove(id);
                return depths[id] = depth;
            }
            foreach (var id in all.Keys)
            {
                Visit(id);
            }
        }

        /// <summary>Consumes the candidate. The first pack declaring a target wins. Empty selection restores the base.</summary>
        public void Apply(PackSelection selection)
        {
            resources.CheckThread();
            ObjectDisposedException.ThrowIf(disposed, this);
            if (selection.Manager != this || selection.Consumed || applying)
            {
                throw new InvalidOperationException("Invalid, consumed or reentrant selection.");
            }

            if (initialized && !options.AllowHotSwap)
            {
                throw new InvalidOperationException("Runtime changes disabled.");
            }

            applying = true;
            ResourceView next = null;
            var pending = new List<IDisposable>();
            var newChains = new Dictionary<ResourceId, List<ResourceId>>();
            var permitted = new Dictionary<ResourceId, HashSet<ResourceId>>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                foreach (var pack in selection.Packs)
                {
                    var id = pack.Manifest.Id;
                    if (resources.HasPackage(id))
                    {
                        throw new InvalidDataException($"Reserved package ID: {id}");
                    }

                    names.Add(id);
                    if (pack.Assets == null)
                    {
                        continue;
                    }

                    foreach (var descriptor in pack.Assets.Descriptors)
                    {
                        permitted.Add(descriptor.Id, new(descriptor.Dependencies.Select(d => ResourceId.Resolve(id, d))));
                    }

                    foreach (var item in pack.Manifest.AllAssets)
                    {
                        if (item.Target == null)
                        {
                            continue;
                        }

                        var target = ResourceId.Parse(item.Target);
                        var original = resources.Describe(target);
                        if (original.Type != item.Type || original.FormatVersion != item.Version)
                        {
                            throw new InvalidDataException($"Base resource mismatch: {target}");
                        }

                        if (!newChains.TryGetValue(target, out var chain))
                        {
                            newChains.Add(target, chain = []);
                        }

                        chain.Add(new ResourceId(id, item.Id));
                    }
                }
                foreach (var pair in newChains)
                {
                    pair.Value.Add(pair.Key);
                }

                next = resources.CreateView(selection.Packs.Where(p => p.Assets != null).Select(p => p.Assets),
                                newChains.ToDictionary(x => x.Key, x => x.Value[0]), new Storage(selection),
                                (owner, child) => !names.Contains(owner.Package) || permitted[owner].Contains(child));
                selection.Consumed = true;
                foreach (var pack in selection.Packs)
                {
                    pack.Transferred = true;
                }

                var previous = sessions;
                var cleanup = new DisposalBatch();
                try
                {
                    bindings.Apply(next, () =>
                    {
                        foreach (var pack in selection.Order)
                        {
                            if (pack.Manifest.IsMod)
                            {
                                pending.Add(options.StartMod(new ModContent(pack, next)) ??
                                                        throw new InvalidOperationException("Host did not return a mod lifetime."));
                            }
                        }
                    });
                }
                finally
                {
                    // An old loader can throw during cleanup after a successful commit.
                    if (ReferenceEquals(Current, next))
                    {
                        sessions = pending;
                        chains = newChains;
                        initialized = true;
                        for (int i = previous.Count - 1; i >= 0; i--)
                        {
                            cleanup.Dispose(previous[i]);
                        }
                    }
                    else
                    {
                        for (int i = pending.Count - 1; i >= 0; i--)
                        {
                            cleanup.Dispose(pending[i]);
                        }

                        cleanup.Dispose(next);
                    }
                    cleanup.ThrowIfFailed();
                }
            }
            finally
            {
                applying = false;
                selection.Dispose();
            }
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            if (applying)
            {
                throw new InvalidOperationException("Cannot dispose during activation.");
            }

            if (!resources.IsDisposed)
            {
                resources.CheckThread();
            }

            disposed = true;
            var cleanup = new DisposalBatch();
            for (int i = sessions.Count - 1; i >= 0; i--)
            {
                cleanup.Dispose(sessions[i]);
            }

            cleanup.Dispose(bindings);
            cleanup.ThrowIfFailed();
        }
    }
}
