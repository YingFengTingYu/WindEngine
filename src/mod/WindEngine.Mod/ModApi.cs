using System.ComponentModel;

namespace WindEngine.Mod
{

    /// <summary>Marks a synchronous gameplay method for post-build instrumentation.</summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    public sealed class ModHookAttribute(string id) : Attribute
    {
        public string Id { get; } = id;
    }

    /// <summary>Runs the active mod chain when a Task or ValueTask from the game completes successfully.
    /// The callback receives the original arguments. Proceed returns the completed result or the next layer's result.</summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    public sealed class ModResultHookAttribute(string id) : Attribute
    {
        public string Id { get; } = id;
    }

    /// <summary>Catalog entry emitted in the gameplay assembly by WindEngine.Mod.Build.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    public sealed class ModHookExportAttribute(string id, string resultType, string[] parameterTypes) : Attribute
    {
        public ModHookExportAttribute(string id, string resultType, string[] parameterTypes, string[] structureLayouts)
            : this(id, resultType, parameterTypes) => StructureLayouts = structureLayouts;

        public string Id { get; } = id;
        public string ResultType { get; } = resultType;
        public string[] ParameterTypes { get; } = parameterTypes;
        internal string[] StructureLayouts { get; } = [];
    }

    /// <summary>Generates a statically bound game API. The game grants each mod its allowed exports.</summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    public sealed class ModExportAttribute(string id) : Attribute
    {
        public string Id { get; } = id;
    }

    /// <summary>Optional static, parameterless initialization method in a managed mod.</summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    public sealed class ModEntryAttribute : Attribute;

    /// <summary>Registers a static managed mod method for the given gameplay hook.</summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    public sealed class ModCallbackAttribute(string id) : Attribute
    {
        public string Id { get; } = id;
    }

    /// <summary>Binds a typed SDK method to a capability supplied by the game.</summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    public sealed class ModImportAttribute(string id) : Attribute
    {
        public string Id { get; } = id;
    }

    /// <summary>Entry points available to interpreted .NET mod assemblies.</summary>
    public static class ModApi
    {
        public static object? Call(string name, params object?[] arguments) =>
            throw new InvalidOperationException("ModApi.Call is available inside an interpreted mod callback.");

        public static object? Proceed() =>
            throw new InvalidOperationException("ModApi.Proceed is available inside an interpreted mod callback.");
    }

    /// <summary>Implemented by the language runtime selected by the game.</summary>
    public interface IModBackend
    {
        /// <summary>Prepare the mod and register callbacks before it becomes active.
        /// Release a partially constructed interpreter if preparation fails.</summary>
        IDisposable Load(ModContext context, ModPackage package);
    }
}
