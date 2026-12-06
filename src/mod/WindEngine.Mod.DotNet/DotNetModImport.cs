namespace WindEngine.Mod.DotNet
{
    /// <summary>Maps one guest import to a named game API granted by the mod session.</summary>
    public sealed class DotNetModImport
    {
        internal ImportSymbol Key { get; }
        internal string GameApi { get; }
        internal DotNetModAbiType Result { get; }
        internal DotNetModAbiType[] Parameters { get; }
        internal bool UsesLayout { get; }

        private DotNetModImport(string owner, string? declaringType, string member, string gameApi, DotNetModAbiType result, DotNetModAbiType[] parameters)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(owner);
            ArgumentException.ThrowIfNullOrWhiteSpace(member);
            ArgumentException.ThrowIfNullOrWhiteSpace(gameApi);
            ArgumentNullException.ThrowIfNull(result);
            ArgumentNullException.ThrowIfNull(parameters);
            if (result.Element != null)
            {
                throw new ArgumentException("Import results cannot be returned by reference.", nameof(result));
            }
            if (declaringType == null && parameters.Any(p => p?.Element != null))
            {
                throw new ArgumentException("Managed reference parameters require a registered internal call.", nameof(parameters));
            }
            if (parameters.Any(p => p == null || !p.IsStruct && p.TypeName == "System.Void"))
            {
                throw new ArgumentException("Import parameters require non-void ABI types.", nameof(parameters));
            }

            Result = result;
            Parameters = (DotNetModAbiType[])parameters.Clone();
            UsesLayout = result.IsStruct || Parameters.Any(p => p.IsStruct || p.Element != null);
            Key = new(owner, declaringType, member, ImportSymbol.SignatureKey(result.Key, Parameters.Select(p => p.Key)));
            GameApi = gameApi;
        }

        /// <summary>Matches the library and entry point recorded in ImplMap. Values use the managed game API contract.</summary>
        public static DotNetModImport PInvoke(string library, string entryPoint, string gameApi, Type result, params Type[] parameters) =>
            new(library, null, entryPoint, gameApi, result, ScalarTypes(parameters));

        /// <summary>Registers by-value structure and scalar arguments. Structure values use the explicitly declared layouts.</summary>
        public static DotNetModImport PInvokeWithLayout(string library, string entryPoint, string gameApi, DotNetModAbiType result,
            params DotNetModAbiType[] parameters) => new(library, null, entryPoint, gameApi, result, parameters);

        /// <summary>Matches a static internal call by full assembly identity, Cecil type name, method name and signature.</summary>
        public static DotNetModImport InternalCall(string assemblyFullName, string declaringType, string method, string gameApi,
            Type result, params Type[] parameters) =>
            InternalCallWithLayout(assemblyFullName, declaringType, method, gameApi, result, ScalarTypes(parameters));

        /// <summary>Registers a static managed internal call with structure, scalar and managed reference parameters.</summary>
        public static DotNetModImport InternalCallWithLayout(string assemblyFullName, string declaringType, string method, string gameApi,
            DotNetModAbiType result, params DotNetModAbiType[] parameters)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(declaringType);
            return new(assemblyFullName, declaringType, method, gameApi, result, parameters);
        }

        private static DotNetModAbiType[] ScalarTypes(Type[] parameters)
        {
            ArgumentNullException.ThrowIfNull(parameters);
            return Array.ConvertAll<Type, DotNetModAbiType>(parameters, t => t);
        }
    }
}
