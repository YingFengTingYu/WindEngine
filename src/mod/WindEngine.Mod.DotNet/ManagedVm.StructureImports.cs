using Mono.Cecil;

namespace WindEngine.Mod.DotNet
{
    internal sealed partial class ManagedVm
    {
        private void ValidateLayoutImport(DotNetModImport binding, MethodDefinition method)
        {
            if (method.IsPInvokeImpl && !method.IsPreserveSig)
            {
                throw new VmFaultException($"Registered P/Invoke structure imports require PreserveSig: '{method.FullName}'.");
            }
            if (method.Parameters.Any(p => p.IsOut && p.ParameterType is not ByReferenceType))
            {
                throw new VmFaultException($"Registered structure imports require by-value input parameters: '{method.FullName}'.");
            }

            Validate(binding.Result, method.ReturnType);
            for (int i = 0; i < binding.Parameters.Length; i++)
            {
                var layout = binding.Parameters[i];
                var declared = method.Parameters[i].ParameterType;
                if (layout.Element is { } element)
                {
                    Validate(element, ((ByReferenceType)declared).ElementType);
                }
                else
                {
                    Validate(layout, declared);
                }
            }

            void Validate(DotNetModAbiType expected, TypeReference type)
            {
                if (expected.Fields is not { } fields)
                {
                    return;
                }

                var definition = FindGuestType(type);
                if (definition is not { IsValueType: true, IsEnum: false, IsAutoLayout: false, HasGenericParameters: false } ||
                    definition.PackingSize is not (-1 or 0 or 1 or 2 or 4 or 8 or 16 or 32 or 64 or 128) ||
                    definition.CustomAttributes.Any(a => a.AttributeType.FullName is
                        "System.Runtime.CompilerServices.InlineArrayAttribute" or "System.Runtime.CompilerServices.IsByRefLikeAttribute"))
                {
                    throw InvalidLayout(type);
                }

                // Reject references, native integers, marshal directives and nested structures before
                // asking the VM for offsets. The enclosing type and assembly also participated in lookup.
                var members = definition.Fields.Where(f => !f.IsStatic).ToArray();
                if (members.Length != fields.Count)
                {
                    throw InvalidLayout(type);
                }

                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var field in members)
                {
                    if (!seen.Add(field.Name) || !fields.TryGetValue(field.Name, out var registered) || field.HasMarshalInfo ||
                        field.FieldType is TypeSpecification || !field.FieldType.IsPrimitive || !ManagedBcl.ScalarPlatformType(field.FieldType) ||
                        field.FieldType.FullName != registered.Type.FullName)
                    {
                        throw InvalidLayout(type);
                    }
                }

                var (size, offsets) = MemoryLayout(type);
                if (size != expected.Size || offsets.Any(f => fields[f.Field.Name].Offset != f.Offset))
                {
                    throw InvalidLayout(type);
                }
            }

            VmFaultException InvalidLayout(TypeReference type) =>
                new($"Registered import ABI layout mismatch for '{type.FullName}' in '{method.FullName}'.");
        }

        private object? CallLayoutImport(DotNetModImport binding, MethodDefinition method, object?[] values)
        {
            var arguments = new object?[values.Length];
            List<DotNetModReference>? references = null;
            object? result;
            try
            {
                for (int i = 0; i < values.Length; i++)
                {
                    var layout = binding.Parameters[i];
                    var type = method.Parameters[i].ParameterType;
                    if (layout.Element == null)
                    {
                        arguments[i] = ExportValue(layout, type, values[i]);
                        continue;
                    }

                    var element = ((ByReferenceType)type).ElementType;
                    if (values[i] is not VmReference { ElementType: { } actual } slot || TypeKey(actual) != TypeKey(element) ||
                        slot.Owner is Array vector && slot.Location is int && ArrayElementType(vector) is { } underlying && TypeKey(element) != TypeKey(underlying) ||
                        slot.IsReadOnly && layout.Kind != DotNetModReferenceKind.In)
                    {
                        throw new InvalidCastException($"Expected a compatible managed reference to '{element.FullName}' for '{binding.GameApi}'.");
                    }
                    var reference = new DotNetModReference(layout, () => layout.Element.IsStruct
                        ? ExportValue(layout.Element, element, slot.Value)! : ExactScalar(layout.Element, slot.Value),
                        v => slot.Value = ImportValue(layout.Element, element, v));
                    (references ??= []).Add(reference);
                    arguments[i] = reference;
                }
                result = ActiveHook.CallRegisteredImport(binding.GameApi, arguments);
            }
            finally
            {
                // The game may have retained or replaced an entry in the arguments array.
                if (references != null)
                {
                    foreach (var reference in references)
                    {
                        reference.Expire();
                    }
                }
            }
            if (!binding.Result.IsStruct)
            {
                return Boundary(result);
            }

            return ImportValue(binding.Result, method.ReturnType, result);

            object? ExportValue(DotNetModAbiType layout, TypeReference type, object? value)
            {
                if (!layout.IsStruct)
                {
                    return Boundary(value);
                }

                if (value is not GuestObject { IsStruct: true } guest || TypeKey(guest.Type) != TypeKey(type))
                {
                    throw new InvalidCastException($"Expected '{type.FullName}' for '{binding.GameApi}'.");
                }

                ChargeBlock(layout.Size);
                return layout.CreateValue(Encode(guest, type));
            }

            object? ImportValue(DotNetModAbiType layout, TypeReference type, object? value)
            {
                if (!layout.IsStruct)
                {
                    return ExactScalar(layout, value);
                }
                if (value is not DotNetModStructValue record || record.Layout != layout)
                {
                    throw new InvalidCastException($"Game API '{binding.GameApi}' requires a value created by its registered '{layout.TypeName}' layout.");
                }

                ChargeBlock(layout.Size);
                return Decode(record.Bytes, type);
            }

            object ExactScalar(DotNetModAbiType layout, object? value) =>
                value != null && value.GetType() == layout.ScalarType ? value :
                    throw new InvalidCastException($"Expected an exact '{layout.TypeName}' for '{binding.GameApi}'.");
        }
    }
}
