using Mono.Cecil;

namespace WindEngine.Mod.DotNet
{
    internal sealed partial class ManagedVm
    {
        internal static bool ManagedSignature(IMethodSignature signature) =>
            signature.CallingConvention == MethodCallingConvention.Default &&
            (!signature.ExplicitThis || signature.HasThis && signature.Parameters.Count != 0) &&
            IsManagedParameter(signature.ReturnType) && signature.Parameters.All(p => IsManagedParameter(p.ParameterType));

        private static bool IsManagedParameter(TypeReference type) => type switch
        {
            PointerType or SentinelType => false,
            FunctionPointerType nested => ManagedSignature(nested),
            GenericInstanceType generic => IsManagedParameter(generic.ElementType) && generic.GenericArguments.All(IsManagedParameter),
            TypeSpecification spec => IsManagedParameter(spec.ElementType),
            _ => true
        };

        internal VmFunction FunctionPointer(MethodReference site, GenericContext caller, object? receiver, MethodDefinition? definition = null,
            TypeReference? constraint = null)
        {
            var owner = ResolveType(site.DeclaringType, caller);
            var bindings = Bind(site, caller, owner);
            bool virtualCall = receiver != null;
            if (receiver != null && !site.HasThis)
            {
                throw new VmFaultException($"ldvirtftn requires an instance method: '{site.FullName}'.");
            }
            var resolved = !site.HasThis && constraint != null ? StaticInterfaceTarget(site, owner, ResolveType(constraint, caller))
                : receiver is GuestObject ? ResolveFunctionOverride(site, owner, receiver) : null;
            if (resolved is { } implementation)
            {
                // ldvirtftn selects the body now. calli later supplies its own receiver.
                var def = implementation.Method;
                definition = def;
                owner = implementation.Type;
                bindings = GenericContext.For(owner) with { Methods = bindings.Methods };
                // Keep the selected slot's signature until invocation. Closing the parameters
                // here would give distinct methods the same identity after substitution.
                var member = new MethodReference(def.Name, def.ReturnType, owner)
                {
                    HasThis = def.HasThis,
                    ExplicitThis = def.ExplicitThis,
                    CallingConvention = def.CallingConvention
                };
                foreach (var parameter in def.GenericParameters)
                {
                    member.GenericParameters.Add(new GenericParameter(parameter.Name, member));
                }

                foreach (var parameter in def.Parameters)
                {
                    member.Parameters.Add(new ParameterDefinition(parameter.ParameterType));
                }

                if (def.HasGenericParameters)
                {
                    var specialized = new GenericInstanceMethod(member);
                    foreach (var arg in bindings.Methods)
                    {
                        specialized.GenericArguments.Add(arg);
                    }

                    site = specialized;
                }
                else
                {
                    site = member;
                }

                caller = GenericContext.Empty;
                virtualCall = false;
            }
            var key = TypeKey(owner) + "::" + site.Name + "(" +
                string.Join(",", site.Parameters.Select(p => TypeKey(ResolveType(p.ParameterType, GenericContext.Empty)))) + ")<" +
                string.Join(",", bindings.Methods.Select(TypeKey)) + ">:" + TypeKey(ResolveType(site.ReturnType, GenericContext.Empty));
            return new VmFunction(site, caller, virtualCall, key) { Definition = definition };
        }

        internal bool PointerMatches(VmFunction pointer, CallSite signature, GenericContext caller)
        {
            var method = pointer.Method;
            int first = signature.ExplicitThis ? 1 : 0;
            if (!ManagedSignature(signature) ||
                ((int)method.CallingConvention & ~(int)MethodCallingConvention.Generic) != (int)MethodCallingConvention.Default ||
                signature.HasThis != method.HasThis || signature.Parameters.Count - first != method.Parameters.Count)
            {
                return false;
            }
            var owner = ResolveType(method.DeclaringType, pointer.Generics);
            var target = Bind(method, pointer.Generics, owner);
            bool Compatible(TypeReference actual, TypeReference expected) => TypeKey(actual) == TypeKey(expected) ||
                VarianceReference(actual) && VarianceReference(expected) && IsGuestAssignable(actual, expected);
            if (signature.ExplicitThis)
            {
                var receiver = ResolveType(signature.Parameters[0].ParameterType, caller);
                var expected = owner.IsValueType ? new ByReferenceType(owner) : owner;
                if (!Compatible(receiver, expected))
                {
                    return false;
                }
            }
            if (!Compatible(ResolveType(method.ReturnType, target), ResolveType(signature.ReturnType, caller)))
            {
                return false;
            }

            for (int i = 0; i < method.Parameters.Count; i++)
            {
                if (!Compatible(ResolveType(signature.Parameters[first + i].ParameterType, caller),
                                ResolveType(method.Parameters[i].ParameterType, target)))
                {
                    return false;
                }
            }
            return true;
        }
    }

    internal static partial class IlMachine
    {
        private sealed partial class Frame
        {
            private void CallIndirect(CallSite signature)
            {
                var pointer = Pop();
                if (pointer is null || pointer is nint zero && zero == 0)
                {
                    throw new NullReferenceException();
                }

                if (pointer is not VmFunction function || !Vm.PointerMatches(function, signature, generics))
                {
                    throw new ArgumentException($"calli requires a matching managed method handle at IL_{current.Offset:X4} in '{Method.FullName}'.");
                }

                var args = new object?[function.Method.Parameters.Count];
                for (int i = args.Length - 1; i >= 0; i--)
                {
                    args[i] = Pop();
                }

                var receiver = signature.HasThis ? Pop() : null;
                if (receiver != null && !Vm.IsInstance(receiver is VmReference address ? address.Value : receiver,
                                    function.Method.DeclaringType, function.Generics))
                {
                    throw Invalid("calli receiver does not match the declaring type");
                }

                if (IsTailCall())
                {
                    Transfer(function.Method, function.Generics, receiver, args, function.Virtual, null, function.Definition);
                    return;
                }
                var value = Vm.Call(function.Method, function.Generics, receiver, args, function.Virtual, reflectedDefinition: function.Definition);
                if (Vm.ResolveType(signature.ReturnType, generics).MetadataType != MetadataType.Void)
                {
                    Load(value, signature.ReturnType);
                }
            }
        }
    }
}
