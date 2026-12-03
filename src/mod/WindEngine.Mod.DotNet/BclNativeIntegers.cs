using Mono.Cecil;

namespace WindEngine.Mod.DotNet
{
    internal static partial class ManagedBcl
    {
        internal static bool TryNativeInteger(MethodReference method, object? target, object?[] args, out object? result)
        {
            result = null;
            bool signed = method.DeclaringType.MetadataType == MetadataType.IntPtr;
            if (!signed && method.DeclaringType.MetadataType != MetadataType.UIntPtr)
            {
                return false;
            }

            static nint Native(object? value) => value switch
            {
                nint n => n,
                nuint n => unchecked((nint)n),
                int n => n,
                uint n => unchecked((nint)n),
                long n => checked((nint)n),
                ulong n => unchecked((nint)checked((nuint)n)),
                _ => throw new VmFaultException("Expected a native integer.")
            };
            object Number(nint value) => signed ? (object)value : unchecked((nuint)value);
            switch (method.Name, args.Length)
            {
                case (".ctor", 1):
                    result = args[0] is VmFunction or VmReference or VmPointer ? args[0] : Number(Native(args[0]));
                    return true;
                case ("get_Size", 0): result = IntPtr.Size; return true;
                case ("get_Zero", 0): result = Number(0); return true;
                case ("op_Equality" or "op_Inequality", 2):
                    bool equal = args[0] switch
                    {
                        VmReference a when args[1] is VmReference b => a.SameLocation(b),
                        VmPointer a when args[1] is VmPointer b => a.SameRegion(b) && a.Offset == b.Offset,
                        VmFunction a when args[1] is VmFunction b => a.Identity == b.Identity,
                        _ => Equals(args[0], args[1])
                    };
                    result = (method.Name == "op_Equality") == equal; return true;
                case ("Add" or "op_Addition", 2):
                    if (args[0] is VmPointer ptr) { result = ptr.Add(Native(args[1])); return true; }
                    result = Number(unchecked(Native(args[0]) + Native(args[1]))); return true;
                case ("Subtract" or "op_Subtraction", 2):
                    if (args[0] is VmPointer address) { result = address.Add(-Native(args[1])); return true; }
                    result = Number(unchecked(Native(args[0]) - Native(args[1]))); return true;
                case ("ToInt32", 0): result = checked((int)Native(target)); return true;
                case ("ToInt64", 0): result = (long)Native(target); return true;
                case ("ToUInt32", 0): result = checked((uint)(nuint)Native(target)); return true;
                case ("ToUInt64", 0): result = (ulong)(nuint)Native(target); return true;
                case ("ToPointer", 0): result = target; return true;
                case ("op_Explicit" or "op_Implicit", 1):
                    if (args[0] is VmFunction or VmReference or VmPointer)
                    {
                        if (method.ReturnType.MetadataType is not (MetadataType.IntPtr or MetadataType.UIntPtr or MetadataType.Pointer))
                        {
                            throw new VmFaultException("A managed address has no numeric representation.");
                        }

                        result = args[0]; return true;
                    }
                    nint bits = Native(args[0]);
                    result = method.ReturnType.MetadataType switch
                    {
                        MetadataType.Int32 => (object)checked((int)bits),
                        MetadataType.Int64 => (long)bits,
                        MetadataType.UInt32 => checked((uint)(nuint)bits),
                        MetadataType.UInt64 => (ulong)(nuint)bits,
                        MetadataType.UIntPtr => unchecked((nuint)bits),
                        MetadataType.IntPtr or MetadataType.Pointer => bits,
                        _ => throw new VmFaultException($"Unsupported native integer conversion '{method}'.")
                    };
                    return true;
                default: return false;
            }
        }
    }
}
