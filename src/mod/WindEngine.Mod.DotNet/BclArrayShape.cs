using Mono.Cecil;

namespace WindEngine.Mod.DotNet
{
    internal static partial class ManagedBcl
    {
        private static bool TryArrayShape(ManagedVm vm, MethodReference method, object? target, object?[] args, out object? result)
        {
            result = null;
            static Array? Storage(object? value) => value is GuestRectangularArray a ? a.Storage : value as Array;
            static int Rank(object? value) => value is GuestRectangularArray a ? a.Rank : 1;
            static int Start(object? value) => value is GuestRectangularArray a ? a.LowerBound(0) : 0;

            if (method.Name == "CreateInstanceFromArrayType" && !method.HasThis && ValidScalarSignature(method) &&
                method.FullName is "System.Array System.Array::CreateInstanceFromArrayType(System.Type,System.Int32)"
                    or "System.Array System.Array::CreateInstanceFromArrayType(System.Type,System.Int32[])"
                    or "System.Array System.Array::CreateInstanceFromArrayType(System.Type,System.Int32[],System.Int32[])")
            {
                result = CreateArrayFromType(vm, args);
                return true;
            }

            if (method.Name == "CreateInstance" && args.Length >= 2 && args[0] is BclType descriptor)
            {
                var element = descriptor.Metadata;
                if (element.IsByReference || element.IsPointer || element.ContainsGenericParameter ||
                    element.MetadataType is MetadataType.Void or MetadataType.TypedByReference)
                {
                    throw new NotSupportedException($"Unsupported array element '{element}'.");
                }

                int[] lengths;
                int[]? bounds = null;
                switch (args)
                {
                    case [_, int length]: lengths = [length]; break;
                    case [_, int rows, int columns]: lengths = [rows, columns]; break;
                    case [_, int x, int y, int z]: lengths = [x, y, z]; break;
                    case [_, int[] sizes]: lengths = (int[])sizes.Clone(); break;
                    case [_, int[] sizes, int[] origins]: lengths = (int[])sizes.Clone(); bounds = (int[])origins.Clone(); break;
                    case [_, null] or [_, null, _] or [_, _, null]: throw new ArgumentNullException();
                    default: return false;
                }
                if (lengths.Length is 0 || bounds != null && bounds.Length != lengths.Length)
                {
                    throw new ArgumentException("Invalid array dimensions.");
                }

                if (lengths.Length > 32)
                {
                    throw new TypeLoadException("Array rank exceeds 32.");
                }

                if (lengths.Any(length => length < 0))
                {
                    throw new ArgumentOutOfRangeException(nameof(lengths));
                }

                if (lengths.Length == 1 && (bounds == null || bounds[0] == 0))
                {
                    result = vm.NewArray(element, GenericContext.Empty, lengths[0]);
                    return true;
                }
                var shape = new ArrayType(element, lengths.Length);
                if (lengths.Length == 1)
                {
                    shape.Dimensions[0] = new ArrayDimension(0, null);
                }

                result = vm.AllocateRectangularArray(shape, lengths, bounds ?? new int[lengths.Length]);
                return true;
            }

            if (method.Name == "Copy" && args.Length is 3 or 5 && args.Any(a => a is GuestRectangularArray))
            {
                var source = args[0];
                var destination = args.Length == 3 ? args[1] : args[2];
                if (Storage(source) is not { } src || Storage(destination) is not { } dst)
                {
                    throw new ArgumentNullException();
                }

                if (Rank(source) != Rank(destination))
                {
                    throw new RankException();
                }

                int from = args.Length == 5 ? checked(Convert.ToInt32(args[1]) - Start(source)) : 0;
                int to = args.Length == 5 ? checked(Convert.ToInt32(args[3]) - Start(destination)) : 0;
                CopyArray(vm, src, from, dst, to, Convert.ToInt32(args[^1]));
                return true;
            }

            if (method.Name == "Clear" && args.Length is 1 or 3 && args[0] is GuestRectangularArray dest)
            {
                int from = args.Length == 1 ? 0 : checked((int)args[1]! - Start(dest));
                ClearArray(vm, dest.Storage, from, args.Length == 1 ? dest.Storage.Length : (int)args[2]!);
                return true;
            }

            if (Storage(target) is not { } storage)
            {
                return false;
            }

            var matrix = target as GuestRectangularArray;
            switch (method.Name)
            {
                case "get_Length": result = storage.Length; return true;
                case "get_LongLength": result = storage.LongLength; return true;
                case "get_Rank": result = Rank(target); return true;
                case "GetLength" when args is [int dimension]: result = matrix?.Length(dimension) ?? storage.GetLength(dimension); return true;
                case "GetLongLength" when args is [int dimension]: result = matrix != null ? (long)matrix.Length(dimension) : storage.GetLongLength(dimension); return true;
                case "GetLowerBound" when args is [int dimension]: result = matrix?.LowerBound(dimension) ?? storage.GetLowerBound(dimension); return true;
                case "GetUpperBound" when args is [int dimension]: result = matrix?.UpperBound(dimension) ?? storage.GetUpperBound(dimension); return true;
                case "GetValue":
                case "SetValue":
                    bool write = method.Name == "SetValue";
                    var coordinates = args.AsSpan(write ? 1 : 0);
                    var indices = coordinates switch
                    {
                        [int[] ints] => ints,
                        [long[] longs] => Array.ConvertAll(longs, l => checked((int)l)),
                        [null] => throw new ArgumentNullException("indices"),
                        _ => Array.ConvertAll(coordinates.ToArray(), Convert.ToInt32)
                    };
                    int offset = matrix != null ? matrix.Offset(indices) :
                        indices.Length == 1 ? indices[0] : throw new ArgumentException("Expected one index.");
                    var element = matrix?.Type.ElementType ?? vm.ArrayElementType(storage);
                    if (write)
                    {
                        SetArrayValue(vm, storage, element, offset, args[0]);
                    }
                    else
                    {
                        result = GetArrayValue(vm, storage, element, offset);
                    }
                    return true;
                default: return false;
            }
        }

        private static object CreateArrayFromType(ManagedVm vm, object?[] args)
        {
            if (args[0] is null)
            {
                throw new ArgumentNullException("arrayType");
            }

            int[] lengths;
            int[]? lowerBounds = null;
            bool singleLength = args[1] is int;
            if (args[1] is int length)
            {
                ArgumentOutOfRangeException.ThrowIfNegative(length);
                lengths = [length];
            }
            else
            {
                lengths = (int[]?)args[1] ?? throw new ArgumentNullException(nameof(lengths));
                if (args.Length == 3)
                {
                    lowerBounds = (int[]?)args[2] ?? throw new ArgumentNullException(nameof(lowerBounds));
                    if (lengths.Length != lowerBounds.Length)
                    {
                        throw new ArgumentException("Array lengths and lower bounds must have the same rank.");
                    }
                }
            }

            if (args[0] is not BclType { Metadata: ArrayType shape })
            {
                throw new ArgumentException("Expected an array type.", "arrayType");
            }

            if (shape.Rank != lengths.Length)
            {
                throw new ArgumentException("Dimensions must match the rank of the array type.", singleLength ? "arrayType" : null);
            }

            if (shape.Rank > 32)
            {
                throw new TypeLoadException("Array rank exceeds 32.");
            }

            if (shape.IsVector && lowerBounds is [not 0])
            {
                throw new ArgumentException("Vector lower bounds must be zero.");
            }

            for (int i = 0; i < lengths.Length; i++)
            {
                if (lengths[i] < 0)
                {
                    throw new ArgumentOutOfRangeException($"lengths[{i}]", i, "Array lengths must be non-negative.");
                }
            }

            var element = shape.ElementType;
            if (element is PointerType or FunctionPointerType or ByReferenceType ||
                element.MetadataType is MetadataType.Void or MetadataType.TypedByReference || IsOpen(vm, element))
            {
                throw new NotSupportedException($"Unsupported array element '{element}'.");
            }

            // CoreCLR allocates a vector for rank one with a zero lower bound, including T[*].
            if (shape.Rank == 1 && (lowerBounds == null || lowerBounds[0] == 0))
            {
                return vm.NewArray(element, GenericContext.Empty, lengths[0]);
            }

            return vm.AllocateRectangularArray(shape, (int[])lengths.Clone(),
                lowerBounds == null ? new int[lengths.Length] : (int[])lowerBounds.Clone());
        }

        private static object? GetArrayValue(ManagedVm vm, Array storage, TypeReference? element, int offset)
        {
            var value = storage.GetValue(offset);
            return element?.IsValueType == true ? BoxReflectedValue(vm.Copy(value), element) : value;
        }

        private static void SetArrayValue(ManagedVm vm, Array storage, TypeReference? element, int offset, object? value)
        {
            if (element != null)
            {
                var assignedType = ManagedVm.NullableElement(element) ?? element;
                bool boundNumber = IsWideNumericType(assignedType) || IsBigIntegerType(assignedType);
                if (value == null) value = vm.Default(element, GenericContext.Empty);
                else if ((!element.IsValueType || boundNumber || vm.FindGuestType(assignedType)?.IsEnum == true) &&
                    !vm.IsInstance(value, element, GenericContext.Empty)) throw new InvalidCastException();
                else if (element.IsValueType && (boundNumber || vm.FindGuestType(element) != null))
                    value = vm.ConvertValue(value, element, GenericContext.Empty);
                else if (TryUnwrapBoundEnum(value, element, out int number)) value = number;
                else if (value is GuestEnum item && element.IsPrimitive) value = item.Value;
            }
            storage.SetValue(value, offset);
        }
    }
}
