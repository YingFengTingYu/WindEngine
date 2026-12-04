using Mono.Cecil;

namespace WindEngine.Mod.DotNet
{
    internal sealed partial class ManagedVm
    {
        private sealed record GuestHookStructure(TypeDefinition Type, ModHookStructLayout Layout, FieldDefinition[] Fields);

        private GuestHookStructure? activeHookResultLayout;

        private GuestHookStructure? BindHookStructure(string id, TypeReference type)
        {
            if (type.MetadataType != MetadataType.ValueType)
            {
                return null;
            }

            var layout = Context.StructLayout(id, type.FullName);
            // Only IL-owned definitions participate; no CLR Type is needed to bind or copy these fields.
            if (layout is null || assemblies.Find(type) is not
                { IsValueType: true, IsEnum: false, IsSequentialLayout: true, HasGenericParameters: false } definition ||
                definition.CustomAttributes.Any(a => a.AttributeType.FullName is "System.Runtime.CompilerServices.InlineArrayAttribute"
                    or "System.Runtime.CompilerServices.IsByRefLikeAttribute"))
            {
                throw Mismatch();
            }

            var members = definition.Fields.Where(f => !f.IsStatic).ToArray();
            if (members.Length != layout.Fields.Length || members.Select(f => f.Name).Distinct(StringComparer.Ordinal).Count() != members.Length)
            {
                throw Mismatch();
            }

            var byName = members.ToDictionary(field => field.Name, StringComparer.Ordinal);
            var ordered = new FieldDefinition[layout.Fields.Length];
            for (int i = 0; i < ordered.Length; i++)
            {
                var field = layout.Fields[i];
                if (!byName.TryGetValue(field.Name, out var member) || !member.IsPublic || member.HasMarshalInfo ||
                    !member.FieldType.IsPrimitive || member.FieldType is TypeSpecification || member.FieldType.FullName != field.TypeName)
                {
                    throw Mismatch();
                }

                ordered[i] = member;
            }

            return new GuestHookStructure(definition, layout, ordered);

            InvalidDataException Mismatch() => new($"Mod hook '{id}' requires the published field layout of structure '{type.FullName}'.");
        }

        private object? ProceedThroughHook()
        {
            var result = ActiveHook.Proceed();
            var layout = activeHookResultLayout;
            return layout is null ? result : Box(ImportHookStructure(layout, result), layout.Type);
        }

        private GuestObject ImportHookStructure(GuestHookStructure binding, object? value)
        {
            if (value is not ModHookStructValue snapshot || !ReferenceEquals(snapshot.Layout, binding.Layout))
            {
                throw new InvalidCastException($"Expected mod hook structure '{binding.Type.FullName}'.");
            }

            var target = new GuestObject(binding.Type, isStruct: true);
            for (int i = 0; i < binding.Fields.Length; i++)
            {
                WriteField(binding.Fields[i], GenericContext.Empty, target, snapshot.GetField(i));
            }

            return target;
        }

        private ModHookStructValue ExportHookStructure(GuestHookStructure binding, object? value)
        {
            if (value is not GuestObject { IsStruct: true } target || TypeKey(target.Type) != TypeKey(binding.Type))
            {
                throw new InvalidCastException($"Expected managed mod hook structure '{binding.Type.FullName}'.");
            }

            var fields = new object?[binding.Fields.Length];
            for (int i = 0; i < fields.Length; i++)
            {
                fields[i] = ReadField(binding.Fields[i], GenericContext.Empty, target);
            }

            return new ModHookStructValue(binding.Layout, fields);
        }
    }
}
