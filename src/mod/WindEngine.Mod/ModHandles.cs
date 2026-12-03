using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace WindEngine.Mod
{

    /// <summary>A game-owned table of opaque object handles. Release a handle when its entity leaves the game.</summary>
    public sealed class ModHandles
    {
        private readonly ConcurrentDictionary<string, object> objects = new(StringComparer.Ordinal);

        public string Create(object target)
        {
            ArgumentNullException.ThrowIfNull(target);
            var token = Guid.NewGuid().ToString("N");
            objects[token] = target;
            return token;
        }

        public bool TryGet<T>(string token, [NotNullWhen(true)] out T? target) where T : class
        {
            target = objects.TryGetValue(token, out var value) ? value as T : null;
            return target is not null;
        }

        public bool Release(string token) => objects.TryRemove(token, out _);
        public void Clear() => objects.Clear();
    }
}
