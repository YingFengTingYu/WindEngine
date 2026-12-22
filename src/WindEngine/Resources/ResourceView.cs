#nullable enable annotations
namespace WindEngine.Resources
{

    public sealed record ResourceOverride(ResourceId Target, ResourceId Source, ResourceVariant? Variant = null);

    /// <summary>One immutable package selection. References belong to this snapshot. Leases pin its storage.</summary>
    public sealed class ResourceView : IResourceLookup, IDisposable
    {
        internal ResourceManager Store { get; }
        internal ResourceView(ResourceManager store) => Store = store;

        public ResourceMatch Match(ResourceId id) => Store.Match(id);

        public ResourceId Resolve(ResourceId id)
        {
            Store.CheckActive();
            var resolved = Store.Redirect(id);
            _ = Store.Describe(resolved);
            return resolved;
        }

        public ResourceRef<T> Get<T>(ResourceId id) where T : class
        {
            Store.CheckActive();
            return Store.Get<T>(id);
        }
        public ResourceRef<T> GetExact<T>(ResourceId id) where T : class
        {
            Store.CheckActive();
            return Store.GetExact<T>(id);
        }
        public ResourceRef<T> GetExact<T>(ResourceId id, ResourceVariant variant) where T : class
        {
            Store.CheckActive();
            return Store.GetExact<T>(id, variant);
        }
        public bool TryGet<T>(ResourceId id, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ResourceRef<T>? reference) where T : class
        {
            Store.CheckActive();
            return Store.TryGet(id, out reference);
        }

        public ResourceDiagnosticsLevel DiagnosticsLevel => Store.DiagnosticsLevel;
        public ResourceLeaseInfo[] CaptureLeases() => Store.CaptureLeases();
        public ResourceResidency[] CaptureResidency(string package) => Store.CaptureResidency(package);
        public Loading.ResourcePreparationStatus CapturePreparation() => Store.CapturePreparation();

        /// <summary>Stop accepting loads. The last lease or preload releases private packages and storage.</summary>
        public void Dispose() => Store.RetireView();
    }

    public sealed partial class ResourceManager : IResourceLookup
    {
        internal bool SameOwner(ResourceManager other) => ReferenceEquals(parent, other.parent);
        private readonly HashSet<ResourceManager> views = [];
        private ResourceManager parent;
        private IDisposable viewLifetime;
        private Dictionary<ResourceId, ResourceId> redirects;
        private Dictionary<ResourceId, List<ResourceOverride>> conditional;
        internal ResourceEntry CurrentEntry(ResourceId id) => entries[id];
        internal bool IsMounted(ResourceEntry entry) => packages.TryGetValue(entry.Package.Name, out var mounted)
            && ReferenceEquals(mounted, entry.Package);
        private Func<ResourceId, ResourceId, bool> dependencyAllowed;
        private bool retired, closing;

        private ResourceManager(ResourceManager owner, IDisposable? lifetime) :
            this(null, false, owner.InstalledAssets, owner.SupportsBackgroundPreparation)
        {
            Selection = owner.Selection;
            scheduler.Frame = owner.scheduler.Frame;
            scheduler.SetLevel(owner.scheduler.Level);
            OwnerLoop = owner.OwnerLoop;
            BackgroundPreparation = owner.BackgroundPreparation;
            BackgroundPreparationBudgetBytes = owner.BackgroundPreparationBudgetBytes;
            loaders = owner.loaders;
            viewLifetime = lifetime;
        }

        public ResourceDescriptor Describe(ResourceId id)
        {
            CheckThread();
            return entries.TryGetValue(id, out var entry) ? entry.Descriptor
                : throw new KeyNotFoundException($"Resource not declared: {id}");
        }

        public bool HasPackage(string name)
        {
            CheckThread();
            return packages.ContainsKey(name);
        }

        /// <summary>
        /// Borrows the current mounts and takes ownership of additions and lifetime on success only.
        /// An addition with the same name replaces a mount in this view only. Each view has its own
        /// instance cache so a composite asset cannot retain another view's resolved dependencies.
        /// </summary>
        public ResourceView CreateView(IEnumerable<IResourcePackage>? additions = null,
            IReadOnlyDictionary<ResourceId, ResourceId>? overrides = null, IDisposable? lifetime = null,
            Func<ResourceId, ResourceId, bool>? allowDependency = null,
            IEnumerable<ResourceOverride>? replacements = null)
        {
            CheckThread();
            EnsureMutable();
            var child = new ResourceManager(this, lifetime);
            if (additions != null)
            {
                foreach (var package in additions)
                {
                    if (packages.Values.Any(p => ReferenceEquals(package, p)) ||
                        views.Any(v => v.packages.Values.Any(p => ReferenceEquals(package, p))))
                    {
                        throw new ArgumentException("A package instance cannot have multiple owners.");
                    }

                    child.Mount(package);
                }
            }

            foreach (var package in packages.Values)
            {
                if (!child.packages.ContainsKey(package.Name))
                {
                    child.Mount(package);
                }
            }

            child.redirects = new();
            if (overrides != null)
            {
                foreach (var pair in overrides)
                {
                    var target = child.Describe(pair.Key);
                    var source = child.Describe(pair.Value);
                    if (target.Type != source.Type || target.FormatVersion != source.FormatVersion ||
                        overrides.ContainsKey(pair.Value))
                    {
                        throw new InvalidDataException($"Invalid resource override: {pair.Key} -> {pair.Value}");
                    }

                    child.redirects.Add(pair.Key, pair.Value);
                }
            }

            if (replacements != null)
            {
                child.conditional = [];
                foreach (var rule in replacements)
                {
                    var target = child.Describe(rule.Target);
                    var source = child.Describe(rule.Source);
                    var key = rule.Variant?.Normalize();
                    if (target.Type != source.Type || target.FormatVersion != source.FormatVersion ||
                        key != null && !target.Variants.Any(v => v.Variant == key))
                        throw new InvalidDataException($"Invalid resource replacement for {rule.Target}.");
                    if (!child.conditional.TryGetValue(rule.Target, out var list)) child.conditional.Add(rule.Target, list = []);
                    list.Add(rule with { Variant = key });
                }
                if (child.conditional.Values.SelectMany(l => l).Any(r => child.conditional.ContainsKey(r.Source) ||
                    child.redirects.ContainsKey(r.Source))) throw new InvalidDataException("Chained resource replacement.");
            }

            child.parent = this;
            child.dependencyAllowed = allowDependency;
            views.Add(child);
            return new(child);
        }

        internal ResourceId Dependency(ResourceDescriptor owner, string address)
        {
            var id = ResourceId.Resolve(owner.Id.Package, address);
            // Explicit imports and physical texture pages always bind to the named package.
            if (!address.Contains(':') && owner.Type != "wind.tiled-image" && !owner.Properties.ContainsKey("atlas"))
            {
                id = Redirect(id);
            }

            CheckDependency(owner, id);
            return id;
        }

        internal void CheckDependency(ResourceDescriptor owner, ResourceId id)
        {
            if (dependencyAllowed != null && !dependencyAllowed(owner.Id, id))
            {
                throw new InvalidDataException($"Undeclared dependency: {owner.Id} -> {id}");
            }
        }

        private bool Borrows(IResourcePackage package) => parent != null &&
            parent.packages.TryGetValue(package.Name, out var original) && ReferenceEquals(original, package);

        private void EnsureMutable()
        {
            if (parent != null)
            {
                throw new InvalidOperationException("A resource view has immutable mounts.");
            }
        }

        internal void CheckActive()
        {
            CheckThread();
            if (retired)
            {
                throw new ObjectDisposedException(nameof(ResourceView));
            }
        }

        internal void RetireView()
        {
            if (disposed)
            {
                return;
            }

            CheckThread();
            retired = true;
            TryRetire();
        }

        private void TryRetire()
        {
            if (retired && !closing && preloads.Count == 0 && !AllEntries.Any(e => e.Leases > 0 || e.Loading))
            {
                Dispose();
            }
        }
    }
}
