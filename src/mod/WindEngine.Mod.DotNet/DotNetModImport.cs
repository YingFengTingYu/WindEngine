using Mono.Cecil;

namespace WindEngine.Mod.DotNet
{
    /// <summary>Maps one guest import to a named game API granted by the mod session.</summary>
    public sealed class DotNetModImport
    {
        internal readonly record struct Symbol(string LibraryOrAssembly, string? DeclaringType, string Member, string Signature);
        internal Symbol Key { get; }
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
            Key = new(owner, declaringType, member, Signature(result.Key, Parameters.Select(p => p.Key)));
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

        private static string Signature(string result, IEnumerable<string> parameters) =>
            string.Concat(parameters.Prepend(result).Select(p => p.Length + ":" + p));

        internal static Symbol? ReadSymbol(MethodDefinition method, out bool requiresRegistration)
        {
            requiresRegistration = false;
            if (!method.IsStatic || method.HasGenericParameters || method.DeclaringType.HasGenericParameters ||
                method.CallingConvention != MethodCallingConvention.Default || method.MethodReturnType.HasMarshalInfo ||
                method.Parameters.Any(p => p.HasMarshalInfo))
            {
                return null;
            }
            var result = TypeKey(method.ReturnType, true, ref requiresRegistration);
            if (result == null)
            {
                return null;
            }

            var parameters = new string[method.Parameters.Count];
            for (int i = 0; i < parameters.Length; i++)
            {
                var parameter = method.Parameters[i];
                var address = parameter.ParameterType as ByReferenceType;
                if (address != null && (!method.IsInternalCall || method.IsPInvokeImpl))
                {
                    return null;
                }
                var key = TypeKey(address?.ElementType ?? parameter.ParameterType, false, ref requiresRegistration);
                if (key == null)
                {
                    return null;
                }

                if (address != null)
                {
                    requiresRegistration = true;
                    var kind = parameter.IsIn == parameter.IsOut ? DotNetModReferenceKind.Ref :
                        parameter.IsIn ? DotNetModReferenceKind.In : DotNetModReferenceKind.Out;
                    key = DotNetModAbiType.ReferenceKey(kind, key);
                }
                parameters[i] = key;
            }
            var signature = Signature(result, parameters);
            if (method.IsInternalCall)
            {
                if (method.IsPInvokeImpl || method.IsUnmanaged)
                {
                    return null;
                }
                return new(method.Module.Assembly.Name.FullName, method.DeclaringType.FullName, method.Name, signature);
            }
            if (method.IsPInvokeImpl && method.PInvokeInfo is { SupportsLastError: false } pinvoke)
            {
                return new(pinvoke.Module.Name, null, pinvoke.EntryPoint, signature);
            }
            return null;
        }

        private static string? TypeKey(TypeReference type, bool allowVoid, ref bool usesStructure)
        {
            if (type is TypeSpecification or GenericParameter)
            {
                return null;
            }

            var scope = PackageAssemblies.Scope(type);
            if (PackageAssemblies.IsFramework(scope))
            {
                return type.MetadataType is MetadataType.Boolean or MetadataType.String or MetadataType.Byte or MetadataType.SByte or
                            MetadataType.Int16 or MetadataType.UInt16 or MetadataType.Int32 or MetadataType.UInt32 or MetadataType.Int64 or
                            MetadataType.UInt64 or MetadataType.Single or MetadataType.Double || allowVoid && type.MetadataType == MetadataType.Void ? type.FullName : null;
            }

            if (!type.IsValueType || type.HasGenericParameters)
            {
                return null;
            }

            usesStructure = true;
            return DotNetModAbiType.StructKey(scope.FullName, type.FullName);
        }
    }
}
