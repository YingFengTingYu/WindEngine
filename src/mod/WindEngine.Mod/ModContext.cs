namespace WindEngine.Mod
{
    internal sealed record ModHookInfo(string Key, ModHookExportAttribute Signature)
    {
        internal readonly Dictionary<string, ModHookStructLayout> StructLayouts = Signature.StructureLayouts
            .Select(ModHookStructLayout.Parse).ToDictionary(layout => layout.TypeName, StringComparer.Ordinal);
    }

    /// <summary>Bindings provided to one interpreter. Callbacks and game capabilities are synchronous.</summary>
    public sealed class ModContext
    {
        public static readonly TimeSpan ExecutionTimeout = TimeSpan.FromSeconds(1);
        private readonly Dictionary<string, ModHookInfo> exports;
        private readonly Func<object?, string, object?[], object?>? gameApi;
        private readonly Dictionary<string, Func<object?[], object?>> hooks = new(StringComparer.Ordinal);
        private readonly object interpreterLock = new();
        private readonly int loadingThread = Environment.CurrentManagedThreadId;
        private IDisposable? runtime;
        private object? receiver;
        private Func<object?>? continuation;
        internal bool HookSuppressed { get; private set; }

        internal ModContext(string name, Dictionary<string, ModHookInfo> exports, Func<object?, string, object?[], object?>? gameApi)
        {
            Name = name;
            this.exports = exports;
            this.gameApi = gameApi;
        }

        public string Name { get; }
        internal IEnumerable<string> Keys => hooks.Keys;
        // Both fields are protected by ModDispatch.Gate. A retired context stays alive for in-flight calls.
        internal int ActiveCalls;
        internal bool Retired;

        public void Register(string id, Func<object?[], object?> callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            if (runtime is not null || Environment.CurrentManagedThreadId != loadingThread)
            {
                throw new InvalidOperationException("Register hooks while loading the mod.");
            }

            if (!exports.TryGetValue(id, out var hook))
            {
                throw new ArgumentException($"Unknown mod hook '{id}' in '{Name}'.");
            }

            var layout = hook.StructLayouts.GetValueOrDefault(hook.Signature.ResultType);
            if (!hooks.TryAdd(hook.Key, args => layout is null
                ? ModValues.ReadHookResult(callback(args), hook.Signature.ResultType, hook.Key)
                : layout.Normalize(callback(args), hook.Key)))
            {
                throw new ArgumentException($"Duplicate mod hook '{id}' in '{Name}'.");
            }
        }

        internal ModHookStructLayout? StructLayout(string id, string typeName) =>
            FindExport(id).StructLayouts.GetValueOrDefault(typeName);

        internal ModHookStructLayout? StructResultLayout(string id)
        {
            var hook = FindExport(id);
            return hook.StructLayouts.GetValueOrDefault(hook.Signature.ResultType);
        }

        private ModHookInfo FindExport(string id) => exports.TryGetValue(id, out var hook) ? hook :
            throw new ArgumentException($"Unknown mod hook '{id}' in '{Name}'.");

        /// <summary>Checks a typed callback against the signature in the published gameplay DLL.</summary>
        public void ValidateSignature(string id, string resultType, params string[] parameterTypes)
        {
            if (!exports.TryGetValue(id, out var hook))
            {
                throw new ArgumentException($"Unknown mod hook '{id}' in '{Name}'.");
            }

            if (resultType != hook.Signature.ResultType || !parameterTypes.SequenceEqual(hook.Signature.ParameterTypes))
            {
                throw new ArgumentException($"Hook '{id}' expects {hook.Signature.ResultType} ({string.Join(", ", hook.Signature.ParameterTypes)}).");
            }
        }

        public object? CallGame(string name, params object?[] arguments)
        {
            var invoke = RequireGameApi(name);
            foreach (var argument in arguments)
            {
                ModValues.RequireScalar(argument);
            }

            return ModValues.RequireScalar(invoke(receiver, name, arguments));
        }

        // The .NET backend validates and copies every registered ABI argument and result.
        internal object? CallRegisteredImport(string name, object?[] arguments) => RequireGameApi(name)(receiver, name, arguments);

        private Func<object?, string, object?[], object?> RequireGameApi(string name)
        {
            if (HookSuppressed || !Monitor.IsEntered(interpreterLock))
            {
                throw new InvalidOperationException("Game calls are available inside gameplay hooks.");
            }

            if (gameApi is null)
            {
                throw new InvalidOperationException($"This game has not granted '{name}' to '{Name}'.");
            }

            return gameApi;
        }

        public object? Proceed()
        {
            if (HookSuppressed || !Monitor.IsEntered(interpreterLock) || continuation is null)
            {
                throw new InvalidOperationException("Call proceed() at most once inside a gameplay hook.");
            }

            var next = continuation;
            continuation = null;
            return next();
        }

        internal object? Invoke(string key, object? target, object?[] args, Func<object?> next)
        {
            if (!Monitor.TryEnter(interpreterLock, ExecutionTimeout))
            {
                throw new TimeoutException($"Mod '{Name}' is busy while entering '{key}'.");
            }

            var previousTarget = receiver;
            var previousContinuation = continuation;
            bool previousSuppression = HookSuppressed;
            receiver = target;
            continuation = next;
            HookSuppressed = false;
            try { return ModHookReference.Invoke(hooks[key], args, key); }
            catch (Exception ex) { throw new InvalidOperationException($"Mod hook '{key}' in '{Name}' failed.", ex); }
            finally
            {
                receiver = previousTarget;
                continuation = previousContinuation;
                HookSuppressed = previousSuppression;
                Monitor.Exit(interpreterLock);
            }
        }

        internal void RunWithoutHook(Action callback)
        {
            bool previousSuppression = HookSuppressed;
            HookSuppressed = true;
            try { callback(); }
            finally { HookSuppressed = previousSuppression; }
        }

        internal void Activate(IDisposable engine) => runtime = engine;
        internal void Close() => runtime!.Dispose();
    }
}
