using Mono.Cecil;
using Mono.Cecil.Cil;

namespace WindEngine.Mod.DotNet
{
    internal static partial class ManagedBcl
    {
        private sealed record GuestBody(BclMethod Method);
        private sealed record GuestLocal(BclMethod Method, VariableDefinition Variable);
        private sealed record GuestClause(BclMethod Method, ExceptionHandler Handler);

        private static bool TryBody(ManagedVm vm, MethodReference site, object? target, out object? result)
        {
            result = null;
            if (target is GuestBody descriptor && site.DeclaringType.FullName == "System.Reflection.MethodBody")
            {
                var definition = descriptor.Method.Metadata;
                var body = definition.Body;
                switch (site.Name)
                {
                    case "get_InitLocals": result = body.InitLocals; return true;
                    case "get_MaxStackSize": result = body.MaxStackSize; return true;
                    case "get_LocalSignatureMetadataToken": result = body.LocalVarToken.ToInt32(); return true;
                    case "GetILAsByteArray":
                        var bytes = vm.Assemblies.MethodBytes(definition);
                        var copy = vm.NewArray(site.Module.TypeSystem.Byte, GenericContext.Empty, bytes.Length);
                        bytes.CopyTo(copy, 0);
                        result = copy; return true;
                    case "get_LocalVariables":
                        result = new MetadataList(site.ReturnType, body.Variables.Select(v => (object?)new GuestLocal(descriptor.Method, v)).ToArray());
                        return true;
                    case "get_ExceptionHandlingClauses":
                        result = new MetadataList(site.ReturnType, body.ExceptionHandlers.Select(h => (object?)new GuestClause(descriptor.Method, h)).ToArray());
                        return true;
                }
            }
            if (target is GuestLocal local && site.DeclaringType.FullName == "System.Reflection.LocalVariableInfo")
            {
                switch (site.Name)
                {
                    case "get_LocalIndex": result = local.Variable.Index; return true;
                    case "get_IsPinned": result = local.Variable.IsPinned; return true;
                    case "get_LocalType":
                        var signature = local.Variable.VariableType;
                        var scope = GenericContext.For(local.Method.DeclaringType) with { Methods = local.Method.MethodArguments ?? [] };
                        result = new BclType(vm.ResolveType(signature is PinnedType pinned ? pinned.ElementType : signature, scope));
                        return true;
                }
            }
            if (target is GuestClause clause && site.DeclaringType.FullName == "System.Reflection.ExceptionHandlingClause")
            {
                var h = clause.Handler;
                var size = clause.Method.Metadata.Body.CodeSize;
                switch (site.Name)
                {
                    case "get_Flags": result = (int)h.HandlerType; return true;
                    case "get_TryOffset": result = h.TryStart.Offset; return true;
                    case "get_TryLength": result = (h.TryEnd?.Offset ?? size) - h.TryStart.Offset; return true;
                    case "get_HandlerOffset": result = h.HandlerStart.Offset; return true;
                    case "get_HandlerLength": result = (h.HandlerEnd?.Offset ?? size) - h.HandlerStart.Offset; return true;
                    case "get_FilterOffset": result = h.FilterStart?.Offset ?? throw new InvalidOperationException(); return true;
                    case "get_CatchType":
                        if (h.HandlerType != ExceptionHandlerType.Catch)
                        {
                            throw new InvalidOperationException();
                        }

                        var scope = GenericContext.For(clause.Method.DeclaringType) with { Methods = clause.Method.MethodArguments ?? [] };
                        result = h.CatchType == null ? null : new BclType(vm.ResolveType(h.CatchType, scope)); return true;
                }
            }
            return false;
        }
    }
}
