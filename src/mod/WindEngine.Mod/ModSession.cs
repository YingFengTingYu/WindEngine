using System.Reflection;

namespace WindEngine.Mod
{

    /// <summary>One mod slot. Later slots wrap earlier slots. Reload preserves a slot's position.</summary>
    public sealed class ModSession : IDisposable
    {
        private readonly Dictionary<string, ModHookInfo> exports = new(StringComparer.Ordinal);
        private ModContext? active;
        private bool disposed;

        public ModSession(params Assembly[] gameplayAssemblies)
        {
            PortableLibraryCompat.ThrowIfNull(gameplayAssemblies);
            foreach (var assembly in gameplayAssemblies.Distinct())
            {
                foreach (var hook in assembly.GetCustomAttributes<ModHookExportAttribute>())
                {
                    if (!exports.TryAdd(hook.Id, new ModHookInfo(assembly.GetName().Name + ":" + hook.Id, hook)))
                    {
                        throw new ArgumentException($"Multiple gameplay assemblies export '{hook.Id}'.");
                    }
                }
            }
            if (gameplayAssemblies.Length > 0 && exports.Count == 0)
            {
                throw new ArgumentException("No woven [ModHook] methods found. Reference WindEngine.Mod.Build in the gameplay project.");
            }
        }

        public IEnumerable<string> HookIds => exports.Keys;

        /// <summary>Implements this mod's allowed game operations. The target is the C# gameplay receiver.
        /// Return a scalar or an opaque handle. Calls are synchronous on the gameplay thread.</summary>
        public Func<object?, string, object?[], object?>? GameApi { get; init; }

        public void Reload(IModBackend backend, ModPackage package)
        {
            PortableLibraryCompat.ThrowIfNull(backend);
            PortableLibraryCompat.ThrowIfNull(package);
            lock (ModDispatch.Gate) PortableLibraryCompat.ThrowIfDisposed(disposed, this);
            var next = new ModContext(package.EntryPoint, exports, GameApi);
            var runtime = backend.Load(next, package) ?? throw new InvalidOperationException("The mod backend returned no runtime.");
            next.Activate(runtime);
            ModContext? unused;
            try
            {
                lock (ModDispatch.Gate)
                {
                    PortableLibraryCompat.ThrowIfDisposed(disposed, this);
                    unused = ModDispatch.Replace(active, next);
                    active = next;
                }
            }
            catch
            {
                runtime.Dispose();
                throw;
            }
            unused?.Close();
        }

        public void Dispose()
        {
            ModContext? unused;
            lock (ModDispatch.Gate)
            {
                if (disposed)
                {
                    return;
                }

                unused = ModDispatch.Replace(active, null);
                active = null;
                disposed = true;
            }
            unused?.Close();
        }
    }
}
