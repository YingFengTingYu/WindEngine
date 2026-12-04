using Mono.Cecil;
using Mono.Cecil.Cil;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

internal static class VarargIl
{
    internal static void Run(string dll, ModSession session, DotNetModBackend backend, Func<int, int> call, Action<int, string> reject)
    {
        using var assembly = AssemblyDefinition.ReadAssembly(dll);
        var module = assembly.MainModule;
        var contracts = module.GetType("InteropContracts");
        var read = contracts.Methods.Single(m => m.Name == "ReadAliasedVararg");
        var remaining = contracts.Methods.Single(m => m.Name == "Remaining");
        var handle = new FieldDefinition("EscapedArgumentHandle", FieldAttributes.Assembly | FieldAttributes.Static,
            remaining.Parameters[0].ParameterType);
        contracts.Fields.Add(handle);
        var save = new MethodDefinition("SaveArgumentHandle", MethodAttributes.Assembly | MethodAttributes.Static,
            module.TypeSystem.Int32) { CallingConvention = MethodCallingConvention.VarArg };
        contracts.Methods.Add(save);
        var saveCode = save.Body.GetILProcessor();
        saveCode.Emit(OpCodes.Arglist);
        saveCode.Emit(OpCodes.Stsfld, handle);
        saveCode.Emit(OpCodes.Ldc_I4, 45);
        saveCode.Emit(OpCodes.Ret);

        var run = module.GetType(nameof(AsyncCases)).Methods.Single(m => m.Name == nameof(AsyncCases.Run));
        run.Body = new MethodBody(run) { InitLocals = true };
        var local = new VariableDefinition(module.TypeSystem.Int32);
        run.Body.Variables.Add(local);
        var il = run.Body.GetILProcessor();
        var typedReference = il.Create(OpCodes.Ldc_I4, 22);
        var passByReference = il.Create(OpCodes.Ldc_I4, 22);
        var captureHandle = il.Create(OpCodes.Call, save);
        var reuseHandle = il.Create(OpCodes.Ldsfld, handle);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Switch, new[] { typedReference, passByReference, captureHandle, reuseHandle });
        il.Emit(OpCodes.Ldc_I4_M1);
        il.Emit(OpCodes.Ret);
        EmitAliasingCall(typedReference, module.TypeSystem.TypedReference, true);
        EmitAliasingCall(passByReference, new ByReferenceType(module.TypeSystem.Int32), false);
        il.Append(captureHandle);
        il.Emit(OpCodes.Ret);
        il.Append(reuseHandle);
        il.Emit(OpCodes.Call, remaining);
        il.Emit(OpCodes.Ret);

        var package = Package();
        session.Reload(backend, package);
        if (call(0) != 25 || call(1) != 25 || call(2) != 45)
        {
            throw new Exception("The variable-argument call did not share its referenced storage or did not execute.");
        }
        reject(3, "no longer active in this mod invocation");
        session.Reload(backend, package);
        reject(3, "argument handle is uninitialized");

        run.Body = new MethodBody(run);
        il = run.Body.GetILProcessor();
        var fixedTarget = contracts.Methods.Single(m => m.Name == "IgnoreExtra");
        var wrong = new MethodReference(fixedTarget.Name, fixedTarget.ReturnType, contracts)
        {
            CallingConvention = MethodCallingConvention.VarArg
        };
        wrong.Parameters.Add(new ParameterDefinition(new SentinelType(module.TypeSystem.Int32)));
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Call, wrong);
        il.Emit(OpCodes.Ret);
        try
        {
            session.Reload(backend, Package());
            throw new Exception("A variable-argument call without the required fixed argument was staged.");
        }
        catch (Exception error) when (error.ToString().Contains("unresolved variable-argument destination", StringComparison.Ordinal)) { }
        if (call(1) != 25)
        {
            throw new Exception("Failed staging changed the active variable-argument mod.");
        }

        void EmitAliasingCall(Instruction start, TypeReference type, bool typed)
        {
            var site = new MethodReference(read.Name, read.ReturnType, contracts) { CallingConvention = MethodCallingConvention.VarArg };
            site.Parameters.Add(new ParameterDefinition(new SentinelType(type)));
            il.Append(start);
            il.Emit(OpCodes.Stloc, local);
            il.Emit(OpCodes.Ldloca, local);
            if (typed)
            {
                il.Emit(OpCodes.Mkrefany, module.TypeSystem.Int32);
            }
            il.Emit(OpCodes.Call, site);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ldloc, local);
            il.Emit(OpCodes.Ret);
        }

        ModPackage Package()
        {
            using var image = new MemoryStream();
            assembly.Write(image);
            string name = Path.GetFileName(dll);
            return new ModPackage(name, new Dictionary<string, byte[]> { [name] = image.ToArray() });
        }
    }
}
