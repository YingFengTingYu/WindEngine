using Mono.Cecil;

namespace WindEngine.Mod.DotNet
{
    internal static partial class ManagedBcl
    {
        private static bool TryBinarySpan(ManagedVm vm, MethodReference method, object?[] args, out object? result)
        {
            result = null;
            if (method.DeclaringType.FullName != "System.Buffers.Binary.BinaryPrimitives" || method.HasThis ||
                !ValidScalarSignature(method) || args.Length is < 1 or > 2 || args[0] is not BclSpan span ||
                span.Element.MetadataType != MetadataType.Byte || !Matches(method.Parameters[0].ParameterType, span.Type))
            {
                return false;
            }

            var name = method.Name.AsSpan();
            bool attempt = name.StartsWith("Try", StringComparison.Ordinal);
            if (attempt)
            {
                name = name[3..];
            }

            bool write = name.StartsWith("Write", StringComparison.Ordinal);
            if (!write && !name.StartsWith("Read", StringComparison.Ordinal))
            {
                return false;
            }

            name = name[(write ? 5 : 4)..];
            bool big = name.EndsWith("BigEndian", StringComparison.Ordinal);
            if (!big && !name.EndsWith("LittleEndian", StringComparison.Ordinal))
            {
                return false;
            }

            name = name[..^(big ? 9 : 12)];
            if (span.ReadOnly == write || args.Length != (write || attempt ? 2 : 1) ||
                attempt && method.ReturnType.MetadataType != MetadataType.Boolean ||
                write && !attempt && method.ReturnType.MetadataType != MetadataType.Void)
            {
                return false;
            }

            TypeReference scalar;
            if (attempt && !write)
            {
                if (method.Parameters[1].ParameterType is not ByReferenceType output)
                {
                    return false;
                }

                scalar = output.ElementType;
            }
            else
            {
                scalar = write ? method.Parameters[1].ParameterType : method.ReturnType;
            }
            if (scalar.MetadataType is not (MetadataType.Int16 or MetadataType.UInt16 or MetadataType.Int32 or MetadataType.UInt32
                or MetadataType.Int64 or MetadataType.UInt64 or MetadataType.IntPtr or MetadataType.UIntPtr or MetadataType.Single
                or MetadataType.Double) || !name.SequenceEqual(scalar.Name) || !ScalarPlatformType(scalar))
            {
                return false;
            }

            VmReference? destination = null;
            if (!write && attempt && (args[1] is not VmReference { ElementType: { } type } slot || !Matches(type, scalar)))
            {
                throw new VmFaultException("Expected a typed guest output reference for BinaryPrimitives.");
            }

            if (!write && attempt)
            {
                destination = (VmReference)args[1]!;
            }

            int width = vm.MemorySize(scalar);
            if (span.Length < width)
            {
                if (!attempt)
                {
                    throw new ArgumentOutOfRangeException(write ? "destination" : "source");
                }

                if (destination != null)
                {
                    destination.Value = vm.Default(scalar, GenericContext.Empty);
                }

                result = false;
                return true;
            }
            // Encode and Decode use the VM's fixed little-endian scalar representation.
            var bytes = write ? vm.Encode(args[1], scalar) : new byte[width];
            for (int i = 0; i < width; i++)
            {
                var address = span.Address(vm, i);
                int position = big ? width - i - 1 : i;
                if (write)
                {
                    address.Value = bytes[position];
                }
                else
                {
                    bytes[position] = (byte)address.Value!;
                }
            }
            if (!write)
            {
                result = vm.Decode(bytes, scalar);
                if (destination != null)
                {
                    destination.Value = result;
                }
            }
            if (attempt)
            {
                result = true;
            }

            return true;
        }
    }
}
