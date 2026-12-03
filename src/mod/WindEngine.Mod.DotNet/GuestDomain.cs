using Mono.Cecil;
using AssemblyName = System.Reflection.AssemblyName;
using ParsedName = System.Reflection.Metadata.TypeName;

namespace WindEngine.Mod.DotNet
{
    internal sealed class GuestDomain
    {
        internal Dictionary<string, object?> Slots { get; } = new(StringComparer.Ordinal);
        internal GuestDomainSetup Setup { get; } = new();
        // Notifications belong to this mod and fire once per newly admitted stream image.
        internal object? AssemblyLoadHandlers;
    }

    internal sealed class GuestDomainSetup;

    internal sealed partial class ManagedVm
    {
        internal GuestDomain Domain { get; } = new();
    }

    internal static partial class ManagedBcl
    {
        private sealed record GuestAssemblyLoadArgs(GuestAssembly Loaded);
        private enum TypeLookupScope { Caller, Assembly, Module }

        internal static bool IsDomainApi(MethodReference method) => (method.DeclaringType.FullName, method.Name, method.HasThis) switch
        {
            ("System.Type", "GetType", false) => method.Parameters is [{ ParameterType.FullName: "System.String" }]
                or [{ ParameterType.FullName: "System.String" }, { ParameterType.FullName: "System.Boolean" }]
                or [{ ParameterType.FullName: "System.String" }, { ParameterType.FullName: "System.Boolean" }, { ParameterType.FullName: "System.Boolean" }],
            ("System.AppDomain", "get_CurrentDomain", false) or ("System.AppDomain", "get_SetupInformation", true) =>
                method.Parameters.Count == 0,
            ("System.AppDomain", "GetAssemblies", true) => method.Parameters.Count == 0,
            ("System.AppDomain", "add_AssemblyLoad" or "remove_AssemblyLoad", true) => ValidScalarSignature(method) &&
                method.ReturnType.MetadataType == MetadataType.Void && method.Parameters is [{ ParameterType.FullName: "System.AssemblyLoadEventHandler" }],
            ("System.AppDomain", "Load", true) => method.Parameters is [{ ParameterType.FullName: "System.String" or "System.Reflection.AssemblyName" }],
            ("System.AppDomain", "GetData", true) => method.Parameters is [{ ParameterType.FullName: "System.String" }],
            ("System.AppDomain", "SetData", true) => method.Parameters is
                [{ ParameterType.FullName: "System.String" }, { ParameterType.FullName: "System.Object" }],
            _ => false
        };

        private static bool TryDomainApi(ManagedVm vm, MethodReference site, object? target, object?[] args, out object? result)
        {
            result = null;
            if (target is BclType descriptor && site.DeclaringType.FullName == "System.Type" && site.Name == "get_AssemblyQualifiedName")
            {
                result = QualifiedTypeName(vm, descriptor.Metadata);
                return true;
            }
            if (target is GuestAssemblyLoadArgs loaded && site.HasThis && site.Parameters.Count == 0 &&
                site.FullName == "System.Reflection.Assembly System.AssemblyLoadEventArgs::get_LoadedAssembly()")
            {
                result = loaded.Loaded;
                return true;
            }
            if (!IsDomainApi(site))
            {
                return false;
            }

            if (site.DeclaringType.FullName == "System.Type")
            {
                var name = args[0] as string ?? throw new ArgumentNullException("typeName");
                var throws = args.Length > 1 && args[1] is true;
                var ignore = args.Length > 2 && args[2] is true;
                if (name.Length > 16384)
                {
                    throw new VmLimitException("Reflected type name exceeds the mod size limit.");
                }

                var caller = IlMachine.CurrentModule(vm, false);
                var type = ParsedName.TryParse(name, out var parsed, new() { MaxNodes = 128 })
                    ? ResolvePackageTypeName(vm, caller, parsed, ignore, throws) : null;
                if (type == null && throws)
                {
                    throw new TypeLoadException(name);
                }

                result = type == null ? null : new BclType(type);
                return true;
            }
            if (site.Name == "get_CurrentDomain") { result = vm.Domain; return true; }
            if (!ReferenceEquals(target, vm.Domain))
            {
                return false;
            }

            switch (site.Name)
            {
                case "add_AssemblyLoad":
                case "remove_AssemblyLoad":
                    if (args[0] != null && (args[0] is not BclDelegate handler || !Matches(handler.Type, site.Parameters[0].ParameterType)))
                    {
                        throw new InvalidCastException("Expected a guest AssemblyLoadEventHandler.");
                    }

                    vm.Domain.AssemblyLoadHandlers = MergeDelegates(vm, (BclDelegate?)vm.Domain.AssemblyLoadHandlers,
                                            (BclDelegate?)args[0], site.Name == "add_AssemblyLoad");
                    return true;
                case "get_SetupInformation": result = vm.Domain.Setup; return true;
                case "GetAssemblies":
                    var assemblies = vm.Assemblies.Loaded;
                    var array = vm.NewArray(((ArrayType)site.ReturnType).ElementType, GenericContext.Empty, assemblies.Count);
                    var index = 0;
                    foreach (var assembly in assemblies)
                    {
                        array.SetValue(ReflectAssembly(assembly), index++);
                    }

                    result = array; return true;
                case "Load":
                    var id = args[0] switch
                    {
                        string display => new AssemblyName(display),
                        AssemblyName identity => identity,
                        _ => throw new ArgumentNullException("assemblyRef")
                    };
                    result = ReflectAssembly(vm.Assemblies.ByDisplayName(id, vm.Profile.MonoCompatibility) ?? throw new FileNotFoundException(id.FullName));
                    return true;
                case "GetData":
                    vm.Domain.Slots.TryGetValue((string?)args[0] ?? throw new ArgumentNullException("name"), out result);
                    return true;
                case "SetData":
                    var key = (string?)args[0] ?? throw new ArgumentNullException("name");
                    if (args[1] == null)
                    {
                        vm.Domain.Slots.Remove(key);
                    }
                    else
                    {
                        if (!vm.Domain.Slots.ContainsKey(key))
                        {
                            CheckLength(vm.Domain.Slots.Count + 1);
                        }

                        vm.Domain.Slots[key] = args[1];
                    }
                    return true;
                default: return false;
            }
        }

        private static TypeReference? ResolvePackageTypeName(ManagedVm vm, ModuleDefinition caller, ParsedName name,
            bool ignoreCase, bool throws, AssemblyName? enclosing = null, TypeLookupScope lookupScope = TypeLookupScope.Caller)
        {
            vm.Tick();
            var scope = name.AssemblyName?.ToAssemblyName() ?? enclosing;
            if (name.IsArray || name.IsByRef || name.IsPointer)
            {
                var element = ResolvePackageTypeName(vm, caller, name.GetElementType(), ignoreCase, throws, scope, lookupScope);
                if (element == null || element.IsByReference)
                {
                    return null;
                }

                if (name.IsByRef)
                {
                    return new ByReferenceType(element);
                }

                if (name.IsPointer)
                {
                    return new PointerType(element);
                }

                if (element.MetadataType is MetadataType.Void or MetadataType.TypedByReference || name.GetArrayRank() > 32)
                {
                    return null;
                }

                var array = new ArrayType(element, name.GetArrayRank());
                if (!name.IsSZArray && array.Rank == 1)
                {
                    array.Dimensions[0] = new ArrayDimension(0, null);
                }

                return array;
            }
            if (name.IsConstructedGenericType)
            {
                var template = ResolvePackageTypeName(vm, caller, name.GetGenericTypeDefinition(), ignoreCase, throws, scope, lookupScope);
                if (template == null)
                {
                    return null;
                }

                var arguments = name.GetGenericArguments();
                var types = new TypeReference[arguments.Length];
                for (int i = 0; i < types.Length; i++)
                {
                    var arg = ResolvePackageTypeName(vm, caller, arguments[i], ignoreCase, throws);
                    if (arg == null || InvalidGenericArgument(vm, arg))
                    {
                        return null;
                    }

                    types[i] = arg;
                }
                if (template.GenericParameters.Count != types.Length)
                {
                    return null;
                }

                if (vm.FindGuestType(template) is { } generic)
                {
                    try { ValidateConstraints(vm, generic.GenericParameters, types, new GenericContext(types, [])); }
                    catch (ArgumentException) when (!throws) { return null; }
                }
                else if (template.FullName == "System.Nullable`1" && !IsNonNullableValue(vm, types[0]))
                {
                    return null;
                }

                var constructed = new GenericInstanceType(template);
                foreach (var type in types)
                {
                    constructed.GenericArguments.Add(type);
                }

                return constructed;
            }
            var path = MetadataName(name);
            if (lookupScope == TypeLookupScope.Module) return LookupImageType(vm, caller, path, ignoreCase, moduleOnly: true);
            var assembly = scope == null ? caller.Assembly : ReflectionImage(vm, scope);
            if (assembly != null)
            {
                var type = LookupAssemblyType(vm, assembly, path, ignoreCase);
                if (type != null || scope != null || lookupScope == TypeLookupScope.Assembly) return type;
            }
            if (scope != null && !KnownPlatformAssembly(caller, scope))
            {
                if (throws)
                {
                    throw new FileNotFoundException(scope.FullName);
                }

                return null;
            }
            if (scope == null && FrameworkTypeDefinition(caller.TypeSystem.Object)?.Module.Assembly is { } core &&
                LookupAssemblyType(vm, core, path, ignoreCase) is { } systemType) return systemType;
            var platform = NamedPlatformType(caller, path, ignoreCase);
            if (platform != null && scope != null)
            {
                var collections = platform.FullName is "System.Collections.Generic.List`1" or "System.Collections.Generic.Dictionary`2"
                    or "System.Collections.Generic.HashSet`1";
                if (scope.Name!.Equals("System.Collections", StringComparison.OrdinalIgnoreCase) && !collections
                    || scope.Name.Equals("System.Runtime", StringComparison.OrdinalIgnoreCase) && collections)
                {
                    return null;
                }
            }
            return platform;
        }

        private static string MetadataName(ParsedName name) => name.IsNested
            ? MetadataName(name.DeclaringType) + "/" + ParsedName.Unescape(name.Name) : ParsedName.Unescape(name.FullName);

        private static readonly AssemblyName CoreIdentity = typeof(object).Assembly.GetName();
        private static readonly HashSet<string> PlatformIdentities = new(StringComparer.OrdinalIgnoreCase)
            { "System.Private.CoreLib", "mscorlib", "System.Runtime", "netstandard", "System.Collections" };

        private static bool KnownPlatformAssembly(ModuleDefinition module, AssemblyName requested)
        {
            if (requested.Name == null || !PlatformIdentities.Contains(requested.Name))
            {
                return false;
            }

            var core = string.Equals(requested.Name, CoreIdentity.Name, StringComparison.OrdinalIgnoreCase);
            var mapped = module.AssemblyReferences.FirstOrDefault(r => string.Equals(r.Name, requested.Name, StringComparison.OrdinalIgnoreCase)
                && PackageAssemblies.IsFramework(r));
            if (!core && mapped == null)
            {
                return false;
            }

            var version = core ? CoreIdentity.Version : mapped!.Version;
            var token = core ? CoreIdentity.GetPublicKeyToken() : mapped!.PublicKeyToken;
            return (requested.Version == null || requested.Version == version)
                && string.IsNullOrEmpty(requested.CultureName)
                && (requested.GetPublicKeyToken() is not { } supplied || supplied.AsSpan().SequenceEqual(token));
        }

        private static readonly string[] PlatformNames = [
            "System.Object", "System.String", "System.Boolean", "System.Char", "System.SByte", "System.Byte", "System.Int16",
            "System.UInt16", "System.Int32", "System.UInt32", "System.Int64", "System.UInt64", "System.Single", "System.Double",
            "System.IntPtr", "System.UIntPtr", "System.Void", "System.Guid", "System.Decimal", "System.TimeSpan", "System.DateTime", "System.DateTimeOffset",
            "System.Array", "System.ValueType", "System.Enum", "System.Attribute", "System.Type", "System.AppDomain", "System.Exception",
            "System.IDisposable", "System.IComparable", "System.IComparable`1", "System.IEquatable`1", "System.Nullable`1",
            "System.Collections.Generic.List`1", "System.Collections.Generic.Dictionary`2", "System.Collections.Generic.HashSet`1",
            "System.Collections.Generic.IEnumerable`1", "System.Collections.Generic.IEnumerator`1", "System.Collections.Generic.IList`1",
            "System.Collections.Generic.ICollection`1", "System.Collections.Generic.IReadOnlyList`1", "System.Collections.Generic.IReadOnlyCollection`1"
        ];

        private static TypeReference? NamedPlatformType(ModuleDefinition module, string path, bool ignoreCase)
        {
            var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var name = Array.Find(PlatformNames, n => string.Equals(n, path, comparison));
            var ts = module.TypeSystem;
            if (name == null)
            {
                foreach (var owner in GeneratedOwners)
                {
                    if (!string.Equals(owner.Name, path, comparison))
                    {
                        continue;
                    }

                    var separator = owner.Name.LastIndexOf('.');
                    return new TypeReference(owner.Name[..separator], owner.Name[(separator + 1)..], module, ts.CoreLibrary, owner.ValueType);
                }
                return null;
            }
            TypeReference? primitive = name switch
            {
                "System.Object" => ts.Object,
                "System.String" => ts.String,
                "System.Boolean" => ts.Boolean,
                "System.Char" => ts.Char,
                "System.SByte" => ts.SByte,
                "System.Byte" => ts.Byte,
                "System.Int16" => ts.Int16,
                "System.UInt16" => ts.UInt16,
                "System.Int32" => ts.Int32,
                "System.UInt32" => ts.UInt32,
                "System.Int64" => ts.Int64,
                "System.UInt64" => ts.UInt64,
                "System.Single" => ts.Single,
                "System.Double" => ts.Double,
                "System.IntPtr" => ts.IntPtr,
                "System.UIntPtr" => ts.UIntPtr,
                "System.Void" => ts.Void,
                _ => null
            };
            if (primitive != null)
            {
                return primitive;
            }

            int dot = name.LastIndexOf('.');
            var type = new TypeReference(name[..dot], name[(dot + 1)..], module, ts.CoreLibrary,
                name is "System.Guid" or "System.Decimal" or "System.DateTime" or "System.DateTimeOffset" or "System.TimeSpan" or "System.Nullable`1");
            int arity = name.EndsWith("`1", StringComparison.Ordinal) ? 1 : name.EndsWith("`2", StringComparison.Ordinal) ? 2 : 0;
            for (int i = 0; i < arity; i++)
            {
                type.GenericParameters.Add(new GenericParameter("T" + i, type));
            }

            return type;
        }

        private static string? QualifiedTypeName(ManagedVm vm, TypeReference type, bool includeAssembly = true)
        {
            var root = type;
            while (root is ArrayType or PointerType or ByReferenceType)
            {
                root = ((TypeSpecification)root).ElementType;
            }
            if (root is GenericParameter || root is GenericInstanceType && IsOpen(vm, root))
            {
                return null;
            }

            string Name(TypeReference t) => t switch
            {
                GenericInstanceType g => Name(g.ElementType) + "[" + string.Join(",", g.GenericArguments.Select(a => "[" + QualifiedTypeName(vm, a) + "]")) + "]",
                ArrayType a => Name(a.ElementType) + (a.IsVector ? "[]" : a.Rank == 1 ? "[*]" : "[" + new string(',', a.Rank - 1) + "]"),
                ByReferenceType a => Name(a.ElementType) + "&",
                PointerType a => Name(a.ElementType) + "*",
                _ => t.DeclaringType != null ? Name(t.DeclaringType) + "+" + Escape(t.Name) :
                    (string.IsNullOrEmpty(t.Namespace) ? "" : Escape(t.Namespace) + ".") + Escape(t.Name)
            };
            static string Escape(string s) => s.Replace("\\", "\\\\").Replace("+", "\\+").Replace(",", "\\,")
                .Replace("[", "\\[").Replace("]", "\\]").Replace("&", "\\&").Replace("*", "\\*");
            if (!includeAssembly)
            {
                return Name(type);
            }

            var identity = PackageAssemblies.Scope(type);
            string assembly = ReflectedTypeModule(vm, type.Module, type)?.Assembly.Name.FullName ??
                (PackageAssemblies.IsFramework(identity) ? CoreIdentity.FullName : identity.FullName);
            return Name(type) + ", " + assembly;
        }
    }
}
