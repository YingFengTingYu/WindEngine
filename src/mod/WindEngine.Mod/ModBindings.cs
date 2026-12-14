using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace WindEngine.Mod
{
    [EditorBrowsable(EditorBrowsableState.Never)]
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false)]
    public sealed class ModBindingProviderAttribute(
#if !NETSTANDARD2_1
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
#endif
        Type providerType) : Attribute
    {
#if !NETSTANDARD2_1
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
#endif
        public Type ProviderType { get; } = providerType;
    }

    /// <summary>Base of the binding table emitted into the gameplay DLL.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public abstract class ModBindingProvider
    {
        public abstract void Register(ModBindings bindings);
    }

    public sealed class ModBindings
    {
        private readonly Dictionary<string, ModOriginal> functions = new(StringComparer.Ordinal);

        public static ModBindings FromAssemblies(params Assembly[] gameplayAssemblies)
        {
            var bindings = new ModBindings();
            foreach (var assembly in gameplayAssemblies.Distinct())
            {
                if (assembly.GetCustomAttribute<ModBindingProviderAttribute>() is { } marker)
                {
                    var provider = (ModBindingProvider)Activator.CreateInstance(marker.ProviderType)!;
                    provider.Register(bindings);
                }
            }
            return bindings;
        }

        public IEnumerable<string> Names => functions.Keys;

        public void Add(string id, ModOriginal function)
        {
            PortableLibraryCompat.ThrowIfNullOrWhiteSpace(id);
            PortableLibraryCompat.ThrowIfNull(function);
            if (!functions.TryAdd(id, function))
            {
                throw new ArgumentException($"Duplicate game API '{id}'.");
            }
        }

        /// <summary>Captures an immutable choice of the named game APIs for a mod session.</summary>
        public Func<object?, string, object?[], object?> Allow(params string[] names)
        {
            var allowed = new Dictionary<string, ModOriginal>(StringComparer.Ordinal);
            foreach (var name in names)
            {
                allowed[name] = functions.TryGetValue(name, out var function) ? function :
                            throw new ArgumentException($"Unknown game API '{name}'.");
            }

            return (target, name, arguments) => allowed.TryGetValue(name, out var function) ?
                        function(target, arguments) : throw new UnauthorizedAccessException($"Game API '{name}' is not granted to this mod.");
        }
    }
}
