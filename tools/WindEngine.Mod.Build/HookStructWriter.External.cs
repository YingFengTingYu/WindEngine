using Mono.Cecil;
using Mono.Cecil.Cil;

internal sealed partial class HookStructWriter
{
    private Codec WriteExternalCodec(TypeDefinition type, TypeReference snapshot)
    {
        var members = ReadExternalMembers(type);
        var constructor = MatchConstructor(type, members);
        // Use constructor order for both the snapshot and the arguments to newobj.
        var ordered = constructor.Parameters.Select(p => members[p.Name]).ToArray();
        var descriptor = Describe(type, ordered);
        var owner = new TypeDefinition("WindEngine.Mod.Generated", $"<HookStructure>{codecs.Count}",
            TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit, module.TypeSystem.Object);
        module.Types.Add(owner);
        var valueType = module.ImportReference(type);
        var encode = WriteEncode(owner, valueType, snapshot, ordered, descriptor);
        var decode = new MethodDefinition("<WindModDecode>", MethodAttributes.Assembly | MethodAttributes.Static, valueType);
        decode.Parameters.Add(new ParameterDefinition(snapshot));
        owner.Methods.Add(decode);

        var il = decode.Body.GetILProcessor();
        var validate = module.ImportReference(snapshotType.Methods.Single(m => m.Name == "ValidateLayout"));
        var getField = module.ImportReference(snapshotType.Methods.Single(m => m.Name == "GetField"));
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldstr, descriptor);
        il.Emit(OpCodes.Callvirt, validate);
        for (int i = 0; i < ordered.Length; i++)
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldc_I4, i);
            il.Emit(OpCodes.Callvirt, getField);
            il.Emit(OpCodes.Unbox_Any, ordered[i].Type);
        }
        il.Emit(OpCodes.Newobj, module.ImportReference(constructor));
        il.Emit(OpCodes.Ret);
        return new(descriptor, encode, decode);
    }

    private Dictionary<string, Member> ReadExternalMembers(TypeDefinition type)
    {
        for (var current = type; current is not null; current = current.DeclaringType)
        {
            if (!(current.IsNested ? current.IsNestedPublic : current.IsPublic) || current.HasGenericParameters)
                throw Unsupported(type, $"'{current.FullName}' must be public and non-generic");
        }

        var members = new Dictionary<string, Member>(StringComparer.OrdinalIgnoreCase);
        void Add(string name, TypeReference scalar, MemberReference reader)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Contains('\0'))
                throw Unsupported(type, $"member '{name}' has an invalid name");
            if (!members.TryAdd(name, new(name, module.ImportReference(scalar), reader)))
                throw Unsupported(type, $"ambiguous members '{members[name].Name}' and '{name}' when ignoring case");
        }

        var backingFields = new HashSet<FieldDefinition>();
        foreach (var property in type.Properties)
        {
            if (property.GetMethod is not { IsPublic: true, IsStatic: false, HasParameters: false } getter)
                continue;

            if (getter.CallingConvention != MethodCallingConvention.Default || getter.HasGenericParameters ||
                getter.MethodReturnType.HasMarshalInfo || !IsFieldScalar(getter.ReturnType))
                throw Unsupported(type, $"getter '{property.Name}' ({getter.ReturnType.FullName}) must return a Boolean or supported numeric scalar by value");
            Add(property.Name, getter.ReturnType, module.ImportReference(getter));
            if (GetBackingField(property) is { } storage)
                backingFields.Add(storage);
        }

        foreach (var field in type.Fields.Where(f => !f.IsStatic))
        {
            if (field.HasMarshalInfo || !IsFieldScalar(field.FieldType))
                throw Unsupported(type, $"field '{field.Name}' ({field.FieldType.FullName}) must be a non-marshaled Boolean or supported numeric scalar");
            if (field.IsPublic)
                Add(field.Name, field.FieldType, module.ImportReference(field));
            else if (!backingFields.Contains(field))
                throw Unsupported(type, $"cannot verify a public scalar getter for non-public field '{field.Name}'");
        }

        if (members.Count == 0 || type.FullName.Contains('\0'))
            throw Unsupported(type, "expected a named structure with public scalar fields or getters");
        return members;
    }

    // Account for hidden state without guessing by field type or emitting private access.
    // Reference assemblies have stub bodies, but retain the C# auto-property metadata.
    private static FieldDefinition? GetBackingField(PropertyDefinition property)
    {
        var getter = property.GetMethod;
        if (getter.HasBody && getter.Body.Instructions is
            [{ OpCode.Code: Code.Ldarg_0 }, { OpCode.Code: Code.Ldfld, Operand: FieldDefinition field }, { OpCode.Code: Code.Ret }])
            return field;

        return property.DeclaringType.Fields.FirstOrDefault(f => f.Name == $"<{property.Name}>k__BackingField" &&
            f.FieldType.MetadataType == getter.ReturnType.MetadataType &&
            f.CustomAttributes.Any(a => a.AttributeType.FullName == "System.Runtime.CompilerServices.CompilerGeneratedAttribute"));
    }

    private static MethodDefinition MatchConstructor(TypeDefinition type, Dictionary<string, Member> members)
    {
        var constructors = type.Methods.Where(m => m.IsConstructor && m.IsPublic && !m.IsStatic).ToArray();
        bool Matches(MethodDefinition constructor)
        {
            if (constructor.Parameters.Count != members.Count || constructor.CallingConvention != MethodCallingConvention.Default ||
                constructor.HasGenericParameters || !constructor.HasThis)
                return false;

            var seen = new HashSet<string>(members.Comparer);
            return constructor.Parameters.All(p => !string.IsNullOrEmpty(p.Name) && seen.Add(p.Name) &&
                members.TryGetValue(p.Name, out var member) && !p.HasMarshalInfo && IsFieldScalar(p.ParameterType) &&
                p.ParameterType.MetadataType == member.Type.MetadataType);
        }

        var matches = constructors.Where(Matches).ToArray();
        if (matches.Length == 1)
            return matches[0];

        var expected = string.Join(", ", members.Values.Select(m => $"{m.Type.FullName} {m.Name}"));
        var candidates = string.Join(", ", constructors.Select(c =>
            $"({string.Join(", ", c.Parameters.Select(p => $"{p.ParameterType.FullName} {p.Name}"))})"));
        var reason = matches.Length == 0 ? "no matching public constructor" : "ambiguous public constructors";
        throw Unsupported(type, $"{reason} for members [{expected}]. Require one parameter per member by name " +
            $"(ignoring case) and exact scalar type. Public constructors: [{candidates}]");
    }
}
