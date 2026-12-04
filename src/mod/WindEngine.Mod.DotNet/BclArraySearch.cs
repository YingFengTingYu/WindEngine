using Mono.Cecil;

namespace WindEngine.Mod.DotNet
{
    internal static partial class ManagedBcl
    {
        private static bool TryArrayBinarySearch(ManagedVm vm, MethodReference method, object?[] args, out object? result)
        {
            result = null;
            if (method.Name != "BinarySearch" || method.HasThis || method.ExplicitThis ||
                method.ReturnType.MetadataType != MetadataType.Int32 ||
                method is not GenericInstanceMethod { GenericArguments: [var element] } ||
                method.Parameters is not [{ ParameterType: ArrayType { IsVector: true } vector },
                    { ParameterType.MetadataType: MetadataType.Int32 }, { ParameterType.MetadataType: MetadataType.Int32 },
                    { ParameterType: var valueType }, { ParameterType: var comparerType }] ||
                !Matches(vector.ElementType, element) || !Matches(valueType, element) ||
                !IsFrameworkGeneric(comparerType, "System.Collections.Generic.IComparer`1", element))
            {
                return false;
            }

            var array = args[0] as Array ?? throw new ArgumentNullException("array");
            int index = (int)args[1]!;
            int length = (int)args[2]!;
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfNegative(length);
            if (array.Length - index < length)
            {
                throw new ArgumentException("Offset and length exceed the bounds of the array.");
            }

            var comparer = OrderingComparer(vm, element, comparerType, args[4]);
            int low = index;
            int high = index + length - 1;
            while (low <= high)
            {
                int middle = low + ((high - low) >> 1);
                int order;
                try
                {
                    order = comparer.Compare(array.GetValue(middle), args[3]);
                }
                catch (Exception error) when (error is not (VmFaultException or VmLimitException))
                {
                    throw new InvalidOperationException("Failed to compare two elements in the array.", error);
                }
                if (order == 0)
                {
                    result = middle;
                    return true;
                }
                if (order < 0)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle - 1;
                }
            }
            result = ~low;
            return true;
        }
    }
}
