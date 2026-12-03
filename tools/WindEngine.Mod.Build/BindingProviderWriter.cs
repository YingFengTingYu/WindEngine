using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class BindingProviderWriter
{
    public static void ValidateAccessibility(MethodDefinition method)
    {
        if (!method.IsPublic)
        {
            throw new NotSupportedException($"[ModExport] requires a public method: {method.FullName}.");
        }

        for (var type = method.DeclaringType; type is not null; type = type.DeclaringType)
        {
            if (type.IsNestedPrivate || type.IsNestedFamily || type.IsNestedFamilyAndAssembly)
            {
                throw new NotSupportedException($"[ModExport] {method.FullName} is inside inaccessible type {type.FullName}.");
            }
        }
    }

    public static void Write(ModuleDefinition module, ModuleDefinition runtime, Dictionary<string, MethodDefinition> exports,
        MethodReference read, MethodReference delegateCtor)
    {
        var baseType = runtime.GetType("WindEngine.Mod.ModBindingProvider");
        var provider = new TypeDefinition("WindEngine.Mod.Generated", "<GameBindings>",
            TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit, module.ImportReference(baseType));
        module.Types.Add(provider);

        var constructor = new MethodDefinition(".ctor", MethodAttributes.Public | MethodAttributes.HideBySig
            | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, module.TypeSystem.Void);
        provider.Methods.Add(constructor);
        var il = constructor.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, module.ImportReference(baseType.Methods.Single(m => m.IsConstructor && !m.IsStatic && m.Parameters.Count == 0)));
        il.Emit(OpCodes.Ret);

        var register = new MethodDefinition("Register", MethodAttributes.Public | MethodAttributes.HideBySig
            | MethodAttributes.Virtual | MethodAttributes.Final, module.TypeSystem.Void);
        var bindings = runtime.GetType("WindEngine.Mod.ModBindings");
        register.Parameters.Add(new ParameterDefinition(module.ImportReference(bindings)));
        register.Overrides.Add(module.ImportReference(baseType.Methods.Single(m => m.Name == "Register")));
        provider.Methods.Add(register);
        il = register.Body.GetILProcessor();
        var add = module.ImportReference(bindings.Methods.Single(m => m.Name == "Add" && m.Parameters.Count == 2
            && m.Parameters[1].ParameterType.FullName == "WindEngine.Mod.ModOriginal"));
        foreach (var (id, method) in exports)
        {
            var bridge = AddBridge(module, provider, id, method, read);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldstr, id);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Ldftn, bridge);
            il.Emit(OpCodes.Newobj, delegateCtor);
            il.Emit(OpCodes.Callvirt, add);
        }
        il.Emit(OpCodes.Ret);

        var attributeCtor = module.ImportReference(runtime.GetType("WindEngine.Mod.ModBindingProviderAttribute")
            .Methods.Single(m => m.IsConstructor));
        var attribute = new CustomAttribute(attributeCtor);
        attribute.ConstructorArguments.Add(new CustomAttributeArgument(attributeCtor.Parameters[0].ParameterType, provider));
        module.Assembly.CustomAttributes.Add(attribute);
    }

    private static MethodDefinition AddBridge(ModuleDefinition module, TypeDefinition provider, string id,
        MethodDefinition method, MethodReference read)
    {
        var bridge = new MethodDefinition($"Invoke_{method.MetadataToken.RID}", MethodAttributes.Private | MethodAttributes.Static,
            module.TypeSystem.Object);
        bridge.Parameters.Add(new ParameterDefinition(module.TypeSystem.Object));
        bridge.Parameters.Add(new ParameterDefinition(new ArrayType(module.TypeSystem.Object)));
        provider.Methods.Add(bridge);
        var il = bridge.Body.GetILProcessor();
        var valid = Instruction.Create(OpCodes.Nop);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldlen);
        il.Emit(OpCodes.Conv_I4);
        il.Emit(OpCodes.Ldc_I4, method.Parameters.Count);
        il.Emit(OpCodes.Beq, valid);
        il.Emit(OpCodes.Ldstr, $"Game API '{id}' expects {method.Parameters.Count} argument(s).");
        var argumentException = new TypeReference("System", "ArgumentException", module, module.TypeSystem.Object.Scope);
        var exceptionCtor = new MethodReference(".ctor", module.TypeSystem.Void, argumentException) { HasThis = true };
        exceptionCtor.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
        il.Emit(OpCodes.Newobj, exceptionCtor);
        il.Emit(OpCodes.Throw);
        il.Append(valid);

        if (!method.IsStatic)
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, method.DeclaringType);
        }
        foreach (var parameter in method.Parameters)
        {
            var typedRead = new GenericInstanceMethod(read);
            typedRead.GenericArguments.Add(parameter.ParameterType);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldc_I4, parameter.Index);
            il.Emit(OpCodes.Ldelem_Ref);
            il.Emit(OpCodes.Ldstr, id);
            il.Emit(OpCodes.Call, typedRead);
        }
        il.Emit(method.IsStatic ? OpCodes.Call : OpCodes.Callvirt, method);
        if (method.ReturnType.MetadataType == MetadataType.Void)
        {
            il.Emit(OpCodes.Ldnull);
        }
        else if (method.ReturnType.IsValueType)
        {
            il.Emit(OpCodes.Box, method.ReturnType);
        }

        il.Emit(OpCodes.Ret);
        return bridge;
    }
}
