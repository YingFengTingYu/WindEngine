using System.Runtime.CompilerServices;
using Mono.Cecil;

namespace WindEngine.Mod.DotNet
{
    internal sealed partial class ModVm(ModContext context, IReadOnlyDictionary<ImportSymbol, DotNetModImport> imports,
        IlLimits limits, RuntimeProfile profile, bool optionalPInvokes)
        : ManagedVm(context.Name, limits, profile, typeof(ModApi).Assembly.GetName())
    {
        private sealed class ImportState
        {
            internal bool ImportResolved;
            internal DotNetModImport? Import;
        }

        private readonly ConditionalWeakTable<MethodDefinition, ImportState> resolvedImports = new();
        private ModContext ActiveHook => DrainingFinalizers ? throw new InvalidOperationException("A mod finalizer has no active gameplay hook.") : context;
        internal override bool HostCallsSuppressed => context.HookSuppressed;
        internal override void WithoutHostCalls(Action callback) => context.RunWithoutHook(callback);

        private CustomAttribute? Attribute(MethodDefinition method, string name) =>
            method.HasCustomAttributes ? method.CustomAttributes.SingleOrDefault(a => a.AttributeType.FullName == typeof(ModApi).Namespace + "." + name &&
                Assemblies.IsHostContract(PackageAssemblies.Scope(a.AttributeType))) : null;

        internal void Load(IlPackage package, IReadOnlyList<IlPackage> libraries)
        {
            var assembly = Open(package, libraries);
            MethodDefinition? entry = null;
            var roots = new List<MethodDefinition>();
            foreach (var method in assembly.Modules.SelectMany(m => m.GetTypes()).SelectMany(t => t.Methods))
            {
                if (Attribute(method, nameof(ModEntryAttribute)) is not null)
                {
                    if (entry != null || method.Parameters.Count != 0 || method.ReturnType.MetadataType != MetadataType.Void)
                    {
                        throw new InvalidDataException("Expected at most one parameterless void [ModEntry].");
                    }

                    ValidateExport(method);
                    entry = method;
                    roots.Add(method);
                }
                if (Attribute(method, nameof(ModCallbackAttribute)) is { } callback)
                {
                    ValidateExport(method, allowStructures: true);
                    var id = ReadId(callback);
                    context.ValidateSignature(id, method.ReturnType.FullName, method.Parameters.Select(CallbackParameterType).ToArray());
                    var resultLayout = BindHookStructure(id, method.ReturnType);
                    var parameterLayouts = method.Parameters.Select(p => BindHookStructure(id, p.ParameterType)).ToArray();
                    context.Register(id, args => InvokeCallback(method, args, resultLayout, parameterLayouts));
                    roots.Add(method);
                }
            }
            CheckReachableMethods(roots);
            if (entry != null)
            {
                Call(entry, GenericContext.Empty, null, []);
            }
        }

        private static void ValidateExport(MethodDefinition method, bool allowStructures = false)
        {
            static bool Scalar(TypeReference t) => t.MetadataType is MetadataType.Boolean or MetadataType.String or MetadataType.SByte
                or MetadataType.Byte or MetadataType.Int16 or MetadataType.UInt16 or MetadataType.Int32 or MetadataType.UInt32
                or MetadataType.Int64 or MetadataType.UInt64 or MetadataType.Single or MetadataType.Double or MetadataType.Object;
            bool SupportedValue(TypeReference type) => Scalar(type) ||
                (allowStructures && type.MetadataType == MetadataType.ValueType && type is not TypeSpecification);
            if (!method.IsStatic || !method.HasBody || method.HasGenericParameters || method.DeclaringType.HasGenericParameters
                || method.CallingConvention != MethodCallingConvention.Default
                || method.IsConstructor || method.Parameters.Any(p => p.ParameterType is ByReferenceType address
                    ? p.IsIn || !Scalar(address.ElementType) || address.ElementType.MetadataType == MetadataType.Object
                    : !SupportedValue(p.ParameterType))
                || method.ReturnType.MetadataType != MetadataType.Void && !SupportedValue(method.ReturnType))
            {
                throw new InvalidDataException($"Unsupported signature on static mod callback or initializer '{method.FullName}'.");
            }
        }

        private static string ReadId(CustomAttribute marker) =>
            marker.ConstructorArguments.Count == 1 && marker.ConstructorArguments[0].Value is string id
            && !string.IsNullOrWhiteSpace(id) ? id : throw new InvalidDataException($"Invalid id for '{marker.AttributeType.Name}'.");

        protected override string? HostImport(MethodDefinition method)
        {
            if (Attribute(method, nameof(ModImportAttribute)) is not { } import) return null;
            if (!method.IsStatic) throw new VmFaultException($"[ModImport] must be static: '{method.FullName}'.");
            return ReadId(import);
        }

        protected override object? InvokeHostMember(MethodReference method, object?[] values)
        {
            if (method.DeclaringType.FullName != typeof(ModApi).FullName || method.HasThis)
            {
                throw new VmFaultException($"Unmapped mod SDK member '{method.FullName}'.");
            }

            return method.Name switch
            {
                nameof(ModApi.Proceed) when values.Length == 0 => ProceedThroughHook(),
                nameof(ModApi.Call) when values is [string id, object?[] inputs] =>
                    ActiveHook.CallGame(id, Array.ConvertAll(inputs, Boundary)),
                _ => throw new VmFaultException($"Unmapped mod SDK member '{method.FullName}'.")
            };
        }

        protected override void ValidateNativeImport(MethodDefinition method) => ResolveImport(method);

        protected override object? InvokeImport(MethodDefinition method, string? id, object?[] values)
        {
            if (id != null) return ActiveHook.CallGame(id, Array.ConvertAll(values, Boundary));
            var binding = ResolveImport(method) ?? throw new PlatformNotSupportedException($"The game has no binding for '{method.FullName}'.");
            return binding.UsesLayout ? CallLayoutImport(binding, method, values) :
                ActiveHook.CallGame(binding.GameApi, Array.ConvertAll(values, Boundary));
        }

        private DotNetModImport? ResolveImport(MethodDefinition method)
        {
            var state = resolvedImports.GetOrCreateValue(method);
            if (state.ImportResolved)
            {
                return state.Import;
            }

            if (ImportSymbol.Read(method, out bool requiresRegistration) is { } symbol)
            {
                if (imports.TryGetValue(symbol, out var api) || !requiresRegistration && method.IsPInvokeImpl && optionalPInvokes)
                {
                    if (api is { UsesLayout: true })
                    {
                        ValidateLayoutImport(api, method);
                    }

                    state.Import = api;
                    state.ImportResolved = true;
                    return api;
                }
            }
            throw MissingImport(method);
        }
    }
}
