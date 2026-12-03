using System.Globalization;
using System.Reflection;
using Mono.Cecil;

namespace WindEngine.Mod.DotNet
{
    internal sealed partial class ManagedVm
    {
        internal void InitializeForUninitializedObject(TypeReference type, TypeDefinition definition)
        {
            if (!definition.IsBeforeFieldInit)
            {
                Initialize(type);
            }
        }
    }

    internal static partial class ManagedBcl
    {
        internal static bool IsActivationApi(MethodReference method)
        {
            if (method.HasThis || method.ExplicitThis)
            {
                return false;
            }

            bool activator = method.Name == "CreateInstance" && CapabilityType(method.DeclaringType, "System.Activator");
            if (method is GenericInstanceMethod generic)
            {
                return activator && generic.GenericArguments.Count == 1 && generic.ElementMethod.GenericParameters.Count == 1 &&
                                !method.HasParameters && (method.ReturnType is GenericParameter { Type: GenericParameterType.Method, Position: 0 } ||
                                    Matches(method.ReturnType, generic.GenericArguments[0]));
            }

            if (method.CallingConvention != MethodCallingConvention.Default || method.HasGenericParameters ||
                            !CapabilityType(method.ReturnType, "System.Object") || method.Parameters.Count == 0 ||
                            !CapabilityType(method.Parameters[0].ParameterType, "System.Type"))
            {
                return false;
            }

            if (activator)
            {
                return method.Parameters.Count == 1 ||
                    (method.Parameters.Count == 2 && CapabilityType(method.Parameters[1].ParameterType, "System.Boolean")) ||
                    (method.Parameters.Count == 5 && CapabilityType(method.Parameters[1].ParameterType, "System.Reflection.BindingFlags", "System.Reflection") &&
                        CapabilityType(method.Parameters[2].ParameterType, ReflectionBinderName, "System.Reflection") &&
                        IsVectorParameter(method.Parameters[3].ParameterType, "System.Object") &&
                        CapabilityType(method.Parameters[4].ParameterType, "System.Globalization.CultureInfo", "System.Globalization"));
            }

            return method.Name == "GetUninitializedObject" && method.Parameters.Count == 1 &&
                (CapabilityType(method.DeclaringType, "System.Runtime.CompilerServices.RuntimeHelpers") ||
                 CapabilityType(method.DeclaringType, "System.Runtime.Serialization.FormatterServices", "System.Runtime.Serialization.Formatters"));
        }

        private static bool TryActivateGuest(ManagedVm vm, MethodReference site, object?[] args, out object? result)
        {
            result = null;
            if (!IsActivationApi(site))
            {
                return false;
            }

            var type = (site, args) switch
            {
                (_, [BclType requested, ..]) => requested.Metadata,
                (GenericInstanceMethod generic, []) when generic.GenericArguments.Count == 1 => generic.GenericArguments[0],
                (_, [null, ..]) => throw new ArgumentNullException("type"),
                _ => throw new ArgumentException("Expected a guest type descriptor.")
            };
            if (args.Length == 5)
            {
                var binder = IsDefaultBinder(args[2]) ? null : args[2];
                var invocation = new ReflectedInvocation((BindingFlags)(int)args[1]!, binder, (CultureInfo?)args[4]);
                result = ActivateGuestWithBinder(vm, site, type, invocation, (object?[]?)args[3]);
            }
            else
            {
                result = ActivateGuest(vm, type, site.Name == "GetUninitializedObject", args is [_, true]);
            }
            return true;
        }

        private static object? ActivateGuestWithBinder(ManagedVm vm, MethodReference site, TypeReference type,
            ReflectedInvocation invocation, object?[]? values)
        {
            if (IsOpen(vm, type))
            {
                throw new ArgumentException("Expected a closed type.");
            }
            if (type.MetadataType == MetadataType.Void || IsArgumentListType(type))
            {
                throw new NotSupportedException($"Cannot construct '{type.FullName}'.");
            }

            var flags = invocation.Flags;
            if ((flags & MemberBindingMask) == 0)
            {
                flags |= BindingFlags.Public | BindingFlags.Instance | BindingFlags.CreateInstance;
                invocation = invocation with { Flags = flags };
            }
            values ??= (object?[])vm.EmptyArray(site.Module.TypeSystem.Object, GenericContext.Empty);
            var definition = vm.FindGuestType(type);
            if (values.Length == 0 && flags.HasFlag(BindingFlags.Public | BindingFlags.Instance) &&
                (definition?.IsValueType == true || type.IsValueType || definition == null))
            {
                return ActivateGuest(vm, type, false, flags.HasFlag(BindingFlags.NonPublic), invocation);
            }
            if (definition == null)
            {
                throw new MissingMethodException(type.FullName, ".ctor");
            }

            var query = new MemberLookup { Flags = flags };
            var finalists = new List<BclMethod>();
            foreach (BclMethod method in InvocationCandidates(vm, site, type, definition, query, "GetConstructors", "ConstructorInfo"))
            {
                vm.Tick();
                var formal = method.Metadata.Parameters;
                if (!IsInvocationArity(method.Metadata, flags, values.Length))
                {
                    continue;
                }
                if (values.Length == formal.Count &&
                    (flags & (BindingFlags.ExactBinding | BindingFlags.InvokeMethod)) == BindingFlags.ExactBinding)
                {
                    var context = GenericContext.For(method.DeclaringType);
                    if (formal.Where((p, i) => values[i] is { } input &&
                        (RuntimeTypeOf(vm, site.Module, input) is not { } actual || !Matches(vm.ResolveType(p.ParameterType, context), actual)))
                        .Any())
                    {
                        continue;
                    }
                }
                finalists.Add(method);
            }
            if (finalists.Count == 0)
            {
                throw new MissingMethodException(type.FullName, ".ctor");
            }

            var candidates = InvocationArray(vm, site, "MethodBase", finalists);
            object? selected;
            object? state;
            try
            {
                selected = BindInvocation(vm, invocation, candidates, ref values, null, null, out state);
            }
            catch (Exception error) when (IsMissingBindingMethod(vm, site, error))
            {
                throw new MissingMethodException($"Constructor on type '{type.FullName}' not found.", error);
            }
            if (selected == null)
            {
                throw new MissingMethodException(type.FullName, ".ctor");
            }

            var signature = selected switch
            {
                BclMethod method => method.Metadata,
                MappedMethod mapped => mapped.Site,
                _ => throw new InvalidCastException("The binder must return a method descriptor.")
            };
            values ??= [];
            if (!signature.HasParameters)
            {
                if (values.Length != 0)
                {
                    throw new NotSupportedException("Cannot invoke the constructor with variable arguments.");
                }
                return ActivateGuest(vm, type, false, true, invocation);
            }
            if (selected is not BclMethod { Metadata.IsConstructor: true } constructor)
            {
                throw new InvalidCastException("The binder must return a constructor descriptor.");
            }

            var instance = ConstructReflected(vm, constructor, values, invocation);
            ReorderInvocation(vm, invocation, ref values, state);
            return instance;
        }

        private static object? ActivateGuest(ManagedVm vm, TypeReference type, bool uninitialized, bool allowNonPublic,
            ReflectedInvocation invocation = default)
        {
            if (IsOpen(vm, type))
            {
                if (uninitialized)
                {
                    throw new MemberAccessException($"Cannot allocate open type '{type.FullName}'.");
                }

                throw new ArgumentException("Expected a closed type.");
            }
            if (type is ArrayType or PointerType or ByReferenceType or FunctionPointerType || type.MetadataType is MetadataType.Void or MetadataType.String)
            {
                if (uninitialized)
                {
                    throw new ArgumentException($"Cannot allocate '{type.FullName}' without a constructor.");
                }

                if (type.MetadataType == MetadataType.Void)
                {
                    throw new NotSupportedException("Cannot construct System.Void.");
                }

                throw new MissingMethodException(type.FullName, ".ctor()");
            }
            if (InvalidGenericArgument(vm, type))
            {
                throw new NotSupportedException($"Cannot box '{type.FullName}'.");
            }

            if (ManagedVm.NullableElement(type) is { } underlying)
            {
                return uninitialized ? ActivateGuest(vm, underlying, true, false) : null;
            }

            var definition = vm.FindGuestType(type);
            if (definition == null || PackageAssemblies.IsFramework(PackageAssemblies.Scope(type)))
            {
                if (CapabilityType(type, "System.Object"))
                {
                    return new object();
                }

                if (CapabilityType(type, SafeFileHandleName) && !uninitialized)
                {
                    return new EmptyFileHandle(type, 0);
                }

                if (IsIndexOrRange(type) || IsParameterModifier(type) ||
                    type.IsValueType && ScalarPlatformType(type) && (type.IsPrimitive || type.MetadataType is MetadataType.IntPtr or MetadataType.UIntPtr ||
                                    type.FullName is "System.Guid" or "System.TimeSpan" or "System.DateTime" or "System.DateTimeOffset" or "System.Decimal"))
                {
                    return vm.Default(type, GenericContext.Empty);
                }

                throw new VmFaultException($"Object activation requires a package-local type, got '{type.FullName}'.");
            }
            if (definition.IsAbstract)
            {
                if (uninitialized)
                {
                    throw new MemberAccessException($"Cannot allocate abstract type '{type.FullName}'.");
                }

                throw new MissingMethodException(type.FullName, ".ctor()");
            }
            if (definition.BaseType is { } parent && CapabilityType(parent, "System.MulticastDelegate"))
            {
                throw new ArgumentException("A delegate requires a target method.");
            }

            if (uninitialized)
            {
                vm.InitializeForUninitializedObject(type, definition);
                return definition.IsValueType ? vm.Default(type, GenericContext.Empty) : vm.AllocateObject(type, false);
            }
            var ctor = definition.Methods.FirstOrDefault(m => m.IsConstructor && !m.IsStatic && !m.HasParameters);
            if (ctor == null && definition.IsValueType)
            {
                return vm.Default(type, GenericContext.Empty);
            }

            if (ctor == null || (!ctor.IsPublic && !allowNonPublic))
            {
                throw new MissingMethodException(type.FullName, ".ctor()");
            }

            var instance = vm.AllocateObject(type, definition.IsValueType);
            InvokeMember(vm, ctor, type, instance, [], invocation: invocation);
            return instance;
        }
    }
}
