using Mono.Cecil;

namespace WindEngine.Mod.DotNet
{
    // Numeric guest data only. A cookie is never interpreted as a host or VM address.
    internal readonly record struct GuestArgumentHandle(nint Cookie);

    internal sealed partial class ManagedVm
    {
        // ECMA-335 calling-convention flags occupy the upper nibble.
        private static bool IsVarArg(MethodReference method) =>
            ((int)method.CallingConvention & 0x0f) == (int)MethodCallingConvention.VarArg;
    }

    internal static partial class ManagedBcl
    {
        internal static bool IsArgumentHandle(TypeReference type) => type is not TypeSpecification &&
            type.FullName == "System.RuntimeArgumentHandle" && ScalarPlatformType(type);

        internal static bool IsArgumentListType(TypeReference type) => type is not TypeSpecification &&
            type.FullName is "System.ArgIterator" or "System.RuntimeArgumentHandle" && ScalarPlatformType(type);

        private static bool TryArgumentIterator(MethodReference method, object?[] args, out object? result)
        {
            result = null;
            if (method.DeclaringType.FullName != "System.ArgIterator" || !method.HasThis || !ValidScalarSignature(method))
            {
                return false;
            }

            switch (method.FullName)
            {
                case "System.Void System.ArgIterator::.ctor(System.RuntimeArgumentHandle)":
                case "System.Void System.ArgIterator::.ctor(System.RuntimeArgumentHandle,System.Void*)":
                    if (args[0] is not GuestArgumentHandle handle)
                    {
                        throw new InvalidCastException("Expected a guest argument handle.");
                    }

                    if (handle.Cookie == 0)
                    {
                        throw new ArgumentException("The argument handle is uninitialized.", "arglist");
                    }

                    throw new NotSupportedException("The mod interpreter has no variable-argument ABI.");
                case "System.Void System.ArgIterator::End()": return true;
                case "System.Int32 System.ArgIterator::GetRemainingCount()": result = 0; return true;
                case "System.TypedReference System.ArgIterator::GetNextArg()":
                case "System.TypedReference System.ArgIterator::GetNextArg(System.RuntimeTypeHandle)":
                case "System.RuntimeTypeHandle System.ArgIterator::GetNextArgType()":
                    throw new NotSupportedException("The mod interpreter cannot enumerate variable arguments.");
                default: return false;
            }
        }
    }
}
