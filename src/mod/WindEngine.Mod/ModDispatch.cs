using System.ComponentModel;

namespace WindEngine.Mod
{
    [EditorBrowsable(EditorBrowsableState.Never)]
    public delegate object? ModOriginal(object? target, object?[] arguments);

    /// <summary>Entry points emitted into gameplay DLLs by WindEngine.Mod.Build.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static class ModDispatch
    {
        internal static readonly object Gate = new();
        private static readonly List<ModContext> installed = [];
        private static volatile Dictionary<string, ModContext[]> chains = new(StringComparer.Ordinal);
        [ThreadStatic] private static HashSet<string>? executing;

        // Caller holds Gate. Publish all the registrations for one mod at once.
        internal static ModContext? Replace(ModContext? previous, ModContext? next)
        {
            int position = previous is null ? installed.Count : installed.IndexOf(previous);
            if (previous is not null)
            {
                installed.RemoveAt(position);
            }

            if (next is not null)
            {
                installed.Insert(position, next);
            }

            chains = installed.SelectMany(mod => mod.Keys.Select(key => (key, mod)))
                        .GroupBy(entry => entry.key, StringComparer.Ordinal)
                        .ToDictionary(group => group.Key, group => group.Select(entry => entry.mod).ToArray(), StringComparer.Ordinal);
            if (previous is null)
            {
                return null;
            }

            previous.Retired = true;
            return previous.ActiveCalls == 0 ? previous : null;
        }

        // The original, unmodified path takes no lock and allocates no argument array.
        public static bool HasHook(string key) => chains.ContainsKey(key) && executing?.Contains(key) != true;

        internal static bool IsExecuting(string key) => executing?.Contains(key) == true;

        public static bool TryInvoke(string key, object? target, object?[] arguments, ModOriginal original, out object? result)
        {
            result = null;
            ModContext[]? chain;
            lock (Gate)
            {
                if (!chains.TryGetValue(key, out chain))
                {
                    return false;
                }

                executing ??= new(StringComparer.Ordinal);
                if (!executing.Add(key))
                {
                    return false;
                }

                foreach (var mod in chain)
                {
                    mod.ActiveCalls++;
                }
            }
            try
            {
                result = InvokeLayer(chain.Length - 1);
                return true;
            }
            finally
            {
                executing.Remove(key);
                List<ModContext>? unused = null;
                lock (Gate)
                    foreach (var mod in chain)
                    {
                        if (--mod.ActiveCalls == 0 && mod.Retired)
                        {
                            (unused ??= []).Add(mod);
                        }
                    }

                if (unused is not null)
                {
                    foreach (var mod in unused)
                    {
                        mod.Close();
                    }
                }
            }

            object? InvokeLayer(int index) => index < 0 ? original(target, arguments) :
                chain[index].Invoke(key, target, arguments, () => InvokeLayer(index - 1));
        }

        public static T ReadResult<T>(object? value, string key) => ModValues.Read<T>(value, key);
    }
}
