using System.Runtime.Loader;
using System.Runtime.InteropServices;
using Hello.Mod;
using Mono.Cecil;
using Mono.Cecil.Cil;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

internal static class IndirectIlProbe
{
    public static void Run()
    {
        using var assembly = AssemblyDefinition.CreateAssembly(new("InstanceCalli", new Version(1, 0)), "InstanceCalli", ModuleKind.Dll);
        var module = assembly.MainModule;
        var baseType = AddType("Original", module.TypeSystem.Object);
        var derived = AddType("Derived", baseType);
        var baseCtor = Constructor(baseType, module.ImportReference(typeof(object).GetConstructor(Type.EmptyTypes)!));
        var derivedCtor = Constructor(derived, baseCtor);
        var method = Number(baseType, 10, Mono.Cecil.MethodAttributes.NewSlot);
        Number(derived, 20, 0);
        var callback = new MethodDefinition("Run",
            Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Static, module.TypeSystem.Int32);
        callback.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
        baseType.Methods.Add(callback);
        var marker = new CustomAttribute(module.ImportReference(typeof(ModCallbackAttribute).GetConstructor([typeof(string)])!));
        marker.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, "score.award.v1"));
        callback.CustomAttributes.Add(marker);
        var site = new CallSite(module.TypeSystem.Int32) { HasThis = true };
        var code = callback.Body.GetILProcessor();
        code.Emit(OpCodes.Newobj, derivedCtor);
        code.Emit(OpCodes.Newobj, baseCtor);
        code.Emit(OpCodes.Ldvirtftn, method);
        code.Emit(OpCodes.Calli, site);
        code.Emit(OpCodes.Ret);

        var bytes = Bytes();
        var loader = new AssemblyLoadContext("Indirect CLI probe", isCollectible: true);
        try
        {
            var clr = loader.LoadFromStream(new MemoryStream(bytes)).GetType("Fixture.Original", true)!
                .GetMethod("Run")!.CreateDelegate<Func<int, int>>()(0);
            using var session = new ModSession(typeof(ScoreRules).Assembly);
            var vm = new DotNetModBackend();
            session.Reload(vm, Package(bytes));
            int actual = new ScoreRules(0).Award(0);
            if (clr != 10 || actual != clr)
            {
                throw new InvalidOperationException($"ldvirtftn selected at call time. CLR {clr}, VM {actual}.");
            }

            // An unmanaged convention is rejected during staging, before the body can run.
            site.CallingConvention = MethodCallingConvention.C;
            Reject(() => session.Reload(vm, Package(Bytes())), "unsupported IL operation 'calli'");
            Console.WriteLine("  ldvirtftn / instance calli 10, unmanaged convention rejected");
            TestBlocks(session, vm);
        }
        finally { loader.Unload(); }

        TypeDefinition AddType(string name, TypeReference parent)
        {
            var type = new TypeDefinition("Fixture", name, Mono.Cecil.TypeAttributes.Public, parent);
            module.Types.Add(type);
            return type;
        }
        MethodDefinition Constructor(TypeDefinition type, MethodReference parent)
        {
            var ctor = new MethodDefinition(".ctor", Mono.Cecil.MethodAttributes.Public |
                Mono.Cecil.MethodAttributes.SpecialName | Mono.Cecil.MethodAttributes.RTSpecialName, module.TypeSystem.Void);
            type.Methods.Add(ctor);
            var body = ctor.Body.GetILProcessor();
            body.Emit(OpCodes.Ldarg_0);
            body.Emit(OpCodes.Call, parent);
            body.Emit(OpCodes.Ret);
            return ctor;
        }
        MethodDefinition Number(TypeDefinition type, int number, Mono.Cecil.MethodAttributes flags)
        {
            var method = new MethodDefinition("Number", Mono.Cecil.MethodAttributes.Public |
                Mono.Cecil.MethodAttributes.Virtual | flags, module.TypeSystem.Int32);
            type.Methods.Add(method);
            var body = method.Body.GetILProcessor();
            body.Emit(OpCodes.Ldc_I4, number);
            body.Emit(OpCodes.Ret);
            return method;
        }
        byte[] Bytes()
        {
            using var stream = new MemoryStream();
            assembly.Write(stream);
            return stream.ToArray();
        }
        static ModPackage Package(byte[] bytes) =>
            new("InstanceCalli.dll", new Dictionary<string, byte[]> { ["InstanceCalli.dll"] = bytes });

        void TestBlocks(ModSession session, DotNetModBackend vm)
        {
            callback.Body = new Mono.Cecil.Cil.MethodBody(callback);
            var il = callback.Body.GetILProcessor();
            var dest = new VariableDefinition(module.TypeSystem.IntPtr);
            var src = new VariableDefinition(module.TypeSystem.IntPtr);
            callback.Body.Variables.Add(dest);
            callback.Body.Variables.Add(src);
            il.Emit(OpCodes.Ldc_I4_8);
            il.Emit(OpCodes.Localloc);
            il.Emit(OpCodes.Stloc, dest);
            il.Emit(OpCodes.Ldc_I4_8);
            il.Emit(OpCodes.Localloc);
            il.Emit(OpCodes.Stloc, src);
            il.Emit(OpCodes.Ldloc, src);
            il.Emit(OpCodes.Ldc_I4_S, (sbyte)42);
            il.Emit(OpCodes.Ldc_I4_8);
            il.Emit(OpCodes.Initblk);
            il.Emit(OpCodes.Ldloc, dest);
            il.Emit(OpCodes.Ldloc, src);
            il.Emit(OpCodes.Ldc_I4_8);
            il.Emit(OpCodes.Cpblk);
            il.Emit(OpCodes.Ldloc, dest);
            il.Emit(OpCodes.Ldc_I4_7);
            il.Emit(OpCodes.Add);
            il.Emit(OpCodes.Ldind_U1);
            il.Emit(OpCodes.Ret);
            byte[] memory = Bytes();
            var scope = new AssemblyLoadContext("Block CLI probe", isCollectible: true);
            try
            {
                var clr = scope.LoadFromStream(new MemoryStream(memory)).GetType("Fixture.Original", true)!
                    .GetMethod("Run")!.CreateDelegate<Func<int, int>>()(0);
                session.Reload(vm, Package(memory));
                var rules = new ScoreRules(0);
                if (clr != 42 || rules.Award(0) != clr)
                {
                    throw new InvalidOperationException("Guest block memory mismatch.");
                }

                // A one-past pointer can be formed. Reading through it must fail in the mod VM.
                var offset = callback.Body.Instructions[^4];
                offset.OpCode = OpCodes.Ldc_I4_8;
                session.Reload(vm, Package(Bytes()));
                Reject(() => rules.Award(0), "outside the guest memory region");
                Console.WriteLine("  localloc / initblk / cpblk 42, one-past read rejected");

                var allocate = new MethodDefinition("Expired",
                    Mono.Cecil.MethodAttributes.Static | Mono.Cecil.MethodAttributes.Private, module.TypeSystem.IntPtr);
                baseType.Methods.Add(allocate);
                var body = allocate.Body.GetILProcessor();
                body.Emit(OpCodes.Ldc_I4_1);
                body.Emit(OpCodes.Localloc);
                body.Emit(OpCodes.Ret);
                callback.Body = new Mono.Cecil.Cil.MethodBody(callback);
                body = callback.Body.GetILProcessor();
                body.Emit(OpCodes.Call, allocate);
                body.Emit(OpCodes.Ldind_U1);
                body.Emit(OpCodes.Ret);
                session.Reload(vm, Package(Bytes()));
                Reject(() => rules.Award(0), "left its frame");
                Console.WriteLine("  reading an expired stack block was rejected");
                TestReleasedMemory(session, vm, rules);
            }
            finally { scope.Unload(); }
        }

        void TestReleasedMemory(ModSession session, DotNetModBackend vm, ScoreRules rules)
        {
            // Invalid lifetime tests only run inside the interpreted VM.
            foreach (bool release in new[] { false, true })
            {
                callback.Body = new Mono.Cecil.Cil.MethodBody(callback);
                var address = new VariableDefinition(module.TypeSystem.IntPtr);
                callback.Body.Variables.Add(address);
                var body = callback.Body.GetILProcessor();
                body.Emit(OpCodes.Ldc_I4_1);
                body.Emit(OpCodes.Call, module.ImportReference(typeof(Marshal).GetMethod(nameof(Marshal.AllocHGlobal), [typeof(int)])!));
                body.Emit(OpCodes.Stloc, address);
                if (release)
                {
                    body.Emit(OpCodes.Ldloc, address);
                    body.Emit(OpCodes.Call, module.ImportReference(typeof(Marshal).GetMethod(nameof(Marshal.FreeHGlobal))!));
                }
                body.Emit(OpCodes.Ldloc, address);
                body.Emit(release ? OpCodes.Ldc_I4_0 : OpCodes.Ldc_I4_1);
                body.Emit(OpCodes.Call, module.ImportReference(typeof(Marshal).GetMethod(nameof(Marshal.ReadByte), [typeof(IntPtr), typeof(int)])!));
                body.Emit(OpCodes.Ret);
                session.Reload(vm, Package(Bytes()));
                Reject(() => rules.Award(0), release ? "has been released" : "outside the guest memory region");
            }
            callback.Body = new Mono.Cecil.Cil.MethodBody(callback);
            var pin = new VariableDefinition(module.ImportReference(typeof(GCHandle)));
            var location = new VariableDefinition(module.TypeSystem.IntPtr);
            callback.Body.Variables.Add(pin);
            callback.Body.Variables.Add(location);
            var code = callback.Body.GetILProcessor();
            code.Emit(OpCodes.Ldc_I4_1);
            code.Emit(OpCodes.Newarr, module.TypeSystem.Byte);
            code.Emit(OpCodes.Ldc_I4_3);
            code.Emit(OpCodes.Call, module.ImportReference(typeof(GCHandle).GetMethod(nameof(GCHandle.Alloc), [typeof(object), typeof(GCHandleType)])!));
            code.Emit(OpCodes.Stloc, pin);
            code.Emit(OpCodes.Ldloca, pin);
            code.Emit(OpCodes.Call, module.ImportReference(typeof(GCHandle).GetMethod(nameof(GCHandle.AddrOfPinnedObject))!));
            code.Emit(OpCodes.Stloc, location);
            code.Emit(OpCodes.Ldloca, pin);
            code.Emit(OpCodes.Call, module.ImportReference(typeof(GCHandle).GetMethod(nameof(GCHandle.Free))!));
            code.Emit(OpCodes.Ldloc, location);
            code.Emit(OpCodes.Ldc_I4_1);
            code.Emit(OpCodes.Stind_I1);
            code.Emit(OpCodes.Ldc_I4_0);
            code.Emit(OpCodes.Ret);
            session.Reload(vm, Package(Bytes()));
            Reject(() => rules.Award(0), "pinned memory has been released");
            Console.WriteLine("  heap bounds, freed allocations and released pins were checked");

            // The address before the first character models layout arithmetic only.
            // Reads of the string header and writes to character data stay within the guest boundary.
            foreach (bool write in new[] { false, true })
            {
                callback.Body = new Mono.Cecil.Cil.MethodBody(callback);
                code = callback.Body.GetILProcessor();
                code.Emit(OpCodes.Ldstr, "hello");
                code.Emit(OpCodes.Conv_U);
                if (write)
                {
                    var offset = typeof(System.Runtime.CompilerServices.RuntimeHelpers)
                        .GetProperty("OffsetToStringData")!.GetMethod!;
                    code.Emit(OpCodes.Call, module.ImportReference(offset));
                    code.Emit(OpCodes.Add);
                    code.Emit(OpCodes.Ldc_I4_0);
                    code.Emit(OpCodes.Stind_I2);
                    code.Emit(OpCodes.Ldc_I4_0);
                }
                else
                {
                    code.Emit(OpCodes.Ldind_I4);
                }

                code.Emit(OpCodes.Ret);
                session.Reload(vm, Package(Bytes()));
                Reject(() => rules.Award(0), write ? "read-only" : "outside the guest memory region");
            }
            Console.WriteLine("  string header reads and character writes were rejected");
        }
    }

    private static void Reject(Action action, string diagnostic)
    {
        try { action(); }
        catch (Exception ex) when (ex.ToString().Contains(diagnostic, StringComparison.Ordinal)) { return; }
        throw new InvalidOperationException($"Expected VM rejection containing '{diagnostic}'.");
    }
}
