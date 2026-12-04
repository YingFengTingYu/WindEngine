using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

internal static class ResultHookWriter
{
    private static bool Scalar(TypeReference type) => type.MetadataType is MetadataType.Boolean or MetadataType.String
        or MetadataType.SByte or MetadataType.Byte or MetadataType.Int16 or MetadataType.UInt16 or MetadataType.Int32
        or MetadataType.UInt32 or MetadataType.Int64 or MetadataType.UInt64 or MetadataType.Single or MetadataType.Double;

    internal static void Validate(MethodDefinition method)
    {
        var type = method.ReturnType;
        var definition = type.GetElementType();
        bool task = type.FullName is "System.Threading.Tasks.Task" or "System.Threading.Tasks.ValueTask" ||
            type is GenericInstanceType { GenericArguments.Count: 1 } generic && Scalar(generic.GenericArguments[0]) &&
            definition.FullName is "System.Threading.Tasks.Task`1" or "System.Threading.Tasks.ValueTask`1";
        if (!task || definition.Scope.Name is not ("System.Runtime" or "System.Private.CoreLib" or "mscorlib" or
            "netstandard" or "System.Threading.Tasks" or "System.Threading.Tasks.Extensions") ||
            !method.HasBody || method.HasGenericParameters || method.DeclaringType.HasGenericParameters ||
            (!method.IsStatic && method.DeclaringType.IsValueType) || method.CallingConvention == MethodCallingConvention.VarArg ||
            method.Parameters.Any(p => !Scalar(p.ParameterType)) || method.Body.Instructions.Any(i => i.OpCode == OpCodes.Jmp))
            throw new NotSupportedException($"[ModResultHook] requires a non-generic gameplay method with scalar value parameters returning Task or ValueTask, optionally with a scalar result: {method.FullName}.");
    }

    internal static void Write(MethodDefinition method, string id, ModuleDefinition runtime, MethodReference catalogEntry)
    {
        var module = method.Module;
        var result = (method.ReturnType as GenericInstanceType)?.GenericArguments[0];
        var attribute = new CustomAttribute(catalogEntry);
        attribute.ConstructorArguments.Add(new(module.TypeSystem.String, id));
        attribute.ConstructorArguments.Add(new(module.TypeSystem.String, result?.FullName ?? "System.Void"));
        attribute.ConstructorArguments.Add(new(new ArrayType(module.TypeSystem.String),
            method.Parameters.Select(p => new CustomAttributeArgument(module.TypeSystem.String, p.ParameterType.FullName)).ToArray()));
        module.Assembly.CustomAttributes.Add(attribute);

        string name = method.ReturnType.IsValueType ? "AfterValueTask" : "AfterTask";
        MethodReference adapter = module.ImportReference(runtime.GetType("WindEngine.Mod.ModResultHooks").Methods
            .Single(m => m.Name == name && m.HasGenericParameters == (result != null)));
        if (result != null)
        {
            var closed = new GenericInstanceMethod(adapter);
            closed.GenericArguments.Add(result);
            adapter = closed;
        }

        var body = method.Body;
        body.SimplifyMacros();
        var il = body.GetILProcessor();
        var first = body.Instructions[0];
        var args = new VariableDefinition(new ArrayType(module.TypeSystem.Object));
        body.Variables.Add(args);
        // The original method may assign to its own arguments before it returns the awaitable.
        il.InsertBefore(first, Instruction.Create(OpCodes.Ldc_I4, method.Parameters.Count));
        il.InsertBefore(first, Instruction.Create(OpCodes.Newarr, module.TypeSystem.Object));
        foreach (var parameter in method.Parameters)
        {
            il.InsertBefore(first, Instruction.Create(OpCodes.Dup));
            il.InsertBefore(first, Instruction.Create(OpCodes.Ldc_I4, parameter.Index));
            il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg, parameter));
            if (parameter.ParameterType.IsValueType) il.InsertBefore(first, Instruction.Create(OpCodes.Box, parameter.ParameterType));
            il.InsertBefore(first, Instruction.Create(OpCodes.Stelem_Ref));
        }
        il.InsertBefore(first, Instruction.Create(OpCodes.Stloc, args));

        foreach (var instruction in body.Instructions.ToArray())
        {
            // There is now work after the host call, so it cannot be a tail call.
            if (instruction.OpCode == OpCodes.Tail) instruction.OpCode = OpCodes.Nop;
            if (instruction.OpCode != OpCodes.Ret) continue;
            // Replace the return in place so existing branches to it also enter the adapter.
            instruction.OpCode = OpCodes.Ldstr;
            instruction.Operand = module.Assembly.Name.Name + ":" + id;
            var target = Instruction.Create(method.IsStatic ? OpCodes.Ldnull : OpCodes.Ldarg_0);
            var arguments = Instruction.Create(OpCodes.Ldloc, args);
            var call = Instruction.Create(OpCodes.Call, adapter);
            il.InsertAfter(instruction, target);
            il.InsertAfter(target, arguments);
            il.InsertAfter(arguments, call);
            il.InsertAfter(call, Instruction.Create(OpCodes.Ret));
        }
        body.OptimizeMacros();
    }
}
