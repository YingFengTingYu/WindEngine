using Mono.Cecil;
using Mono.Cecil.Cil;

internal sealed class HookStructWriter(ModuleDefinition module, ModuleDefinition runtime)
{
    internal sealed record Codec(string Descriptor, MethodDefinition Encode, MethodDefinition Constructor);

    private readonly Dictionary<TypeDefinition, Codec> codecs = [];
    private readonly TypeDefinition snapshotType = runtime.GetType("WindEngine.Mod.ModHookStructValue");

    internal Codec? GetCodec(TypeReference type)
    {
        if (type.MetadataType != MetadataType.ValueType || type is TypeSpecification)
        {
            return null;
        }

        // Define codecs beside the game type so even readonly fields can be restored in a constructor.
        if (type.Resolve() is not { } definition || definition.Module != module)
        {
            throw Unsupported(type, "declare the structure in the gameplay module");
        }

        if (codecs.TryGetValue(definition, out var codec))
        {
            return codec;
        }

        if (!definition.IsValueType || definition.IsEnum || !definition.IsSequentialLayout || definition.HasGenericParameters ||
            definition.CustomAttributes.Any(a => a.AttributeType.FullName is "System.Runtime.CompilerServices.InlineArrayAttribute"
                or "System.Runtime.CompilerServices.IsByRefLikeAttribute"))
        {
            throw Unsupported(type, "use a non-generic sequential structure with independent fields");
        }

        var fields = definition.Fields.Where(f => !f.IsStatic).ToArray();
        if (fields.Length == 0 || type.FullName.Contains('\0') || fields.Select(f => f.Name).Distinct(StringComparer.Ordinal).Count() != fields.Length)
        {
            throw Unsupported(type, "declare at least one uniquely named public instance field");
        }

        foreach (var field in fields)
        {
            if (!field.IsPublic || field.Name.Contains('\0') || field.HasMarshalInfo || !IsFieldScalar(field.FieldType))
            {
                throw Unsupported(type, $"field '{field.Name}' must be a public instance Boolean or supported numeric scalar");
            }
        }

        var descriptor = string.Join('\0', fields.SelectMany(f => new[] { f.Name, f.FieldType.FullName }).Prepend(type.FullName));
        var snapshot = module.ImportReference(snapshotType);
        codec = new(descriptor, WriteEncode(definition, snapshot, fields, descriptor), WriteConstructor(definition, snapshot, fields, descriptor));
        codecs.Add(definition, codec);
        return codec;
    }

    private static bool IsFieldScalar(TypeReference type) => type is not TypeSpecification && type.MetadataType is
        MetadataType.Boolean or MetadataType.SByte or MetadataType.Byte or MetadataType.Int16 or MetadataType.UInt16 or
        MetadataType.Int32 or MetadataType.UInt32 or MetadataType.Int64 or MetadataType.UInt64 or MetadataType.Single or MetadataType.Double;

    private MethodDefinition WriteEncode(TypeDefinition type, TypeReference snapshot, FieldDefinition[] fields, string descriptor)
    {
        var ctor = module.ImportReference(snapshotType.Methods.Single(m => m.IsConstructor && m.IsPublic));
        var method = new MethodDefinition("<WindModEncode>", MethodAttributes.Assembly | MethodAttributes.Static, snapshot);
        var parameter = new ParameterDefinition(type);
        method.Parameters.Add(parameter);
        type.Methods.Add(method);
        var il = method.Body.GetILProcessor();
        il.Emit(OpCodes.Ldstr, descriptor);
        il.Emit(OpCodes.Ldc_I4, fields.Length);
        il.Emit(OpCodes.Newarr, module.TypeSystem.Object);
        for (int i = 0; i < fields.Length; i++)
        {
            var field = fields[i];
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, i);
            il.Emit(OpCodes.Ldarga, parameter);
            il.Emit(OpCodes.Ldfld, field);
            il.Emit(OpCodes.Box, field.FieldType);
            il.Emit(OpCodes.Stelem_Ref);
        }
        il.Emit(OpCodes.Newobj, ctor);
        il.Emit(OpCodes.Ret);
        return method;
    }

    private MethodDefinition WriteConstructor(TypeDefinition type, TypeReference snapshot, FieldDefinition[] fields, string descriptor)
    {
        if (type.Methods.Any(m => m.IsConstructor && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == snapshot.FullName))
        {
            throw Unsupported(type, "the structure constructor takes the reserved hook snapshot type");
        }

        var method = new MethodDefinition(".ctor", MethodAttributes.Assembly | MethodAttributes.HideBySig |
            MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, module.TypeSystem.Void);
        method.Parameters.Add(new ParameterDefinition(snapshot));
        type.Methods.Add(method);
        var validate = module.ImportReference(snapshotType.Methods.Single(m => m.Name == "ValidateLayout"));
        var getField = module.ImportReference(snapshotType.Methods.Single(m => m.Name == "GetField"));
        var il = method.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldstr, descriptor);
        il.Emit(OpCodes.Callvirt, validate);
        for (int i = 0; i < fields.Length; i++)
        {
            var field = fields[i];
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldc_I4, i);
            il.Emit(OpCodes.Callvirt, getField);
            il.Emit(OpCodes.Unbox_Any, field.FieldType);
            il.Emit(OpCodes.Stfld, field);
        }
        il.Emit(OpCodes.Ret);
        return method;
    }

    internal static NotSupportedException Unsupported(TypeReference type, string reason) =>
        new($"Unsupported [ModHook] structure '{type.FullName}': {reason}.");
}
