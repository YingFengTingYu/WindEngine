using Mono.Cecil;

namespace WindEngine.Mod.DotNet
{
    internal sealed partial class ManagedVm
    {
        private static string CallbackParameterType(ParameterDefinition parameter) =>
            parameter.ParameterType is ByReferenceType && parameter.IsOut
                ? "out " + parameter.ParameterType.FullName
                : parameter.ParameterType.FullName;

        private object? InvokeCallback(MethodDefinition method, object?[] arguments,
            GuestHookStructure? resultLayout, GuestHookStructure?[] parameterLayouts)
        {
            object?[]? values = null;
            for (int i = 0; i < arguments.Length; i++)
            {
                if (method.Parameters[i].ParameterType is not ByReferenceType address)
                {
                    if (parameterLayouts[i] is { } layout)
                    {
                        values ??= (object?[])arguments.Clone();
                        values[i] = ImportHookStructure(layout, arguments[i]);
                    }
                    continue;
                }
                if (arguments[i] is not ModHookReference reference)
                {
                    throw new ArgumentException($"Hook parameter {i + 1} of '{method.FullName}' requires a reference.");
                }

                values ??= (object?[])arguments.Clone();
                values[i] = new VmReference(reference.Read,
                    value => reference.Write(Boundary(ConvertValue(value, address.ElementType, GenericContext.Empty))),
                    address.ElementType, owner: reference);
            }

            var previousLayout = activeHookResultLayout;
            activeHookResultLayout = resultLayout;
            try
            {
                var result = Call(method, GenericContext.Empty, null, values ?? arguments);
                return resultLayout is null ? Boundary(result) : ExportHookStructure(resultLayout, result);
            }
            finally
            {
                activeHookResultLayout = previousLayout;
            }
        }
    }
}
