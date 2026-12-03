using System.Runtime.Loader;
using Hello.Mod;
using Mono.Cecil;
using Mono.Cecil.Cil;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

internal static class TailIlProbe
{
    public static void Run()
    {
        using var assembly = AssemblyDefinition.CreateAssembly(new("TailFixture", new Version(1, 0)), "TailFixture", ModuleKind.Dll);
        var module = assembly.MainModule;
        var root = new TypeDefinition("Fixture", "Loops", TypeAttributes.Public, module.TypeSystem.Object);
        var derived = new TypeDefinition("Fixture", "Derived", TypeAttributes.Public, root);
        module.Types.Add(root);
        module.Types.Add(derived);
        var baseCtor = Constructor(root, module.ImportReference(typeof(object).GetConstructor(Type.EmptyTypes)!));
        var ctor = Constructor(derived, baseCtor);
        var direct = Loop(root, "Direct");
        var jump = Loop(root, "Jump");
        var indirect = Loop(root, "Indirect");
        var delegateLoop = Loop(root, "ViaDelegate");
        var slot = Loop(root, "Virtual", MethodAttributes.Virtual | MethodAttributes.NewSlot);
        var implementation = Loop(derived, "Virtual", MethodAttributes.Virtual);
        var negative = slot.Body.GetILProcessor();
        negative.Emit(OpCodes.Ldc_I4_M1);
        negative.Emit(OpCodes.Ret);
        EmitLoop(direct, direct, OpCodes.Call);
        EmitLoop(jump, jump, OpCodes.Jmp);
        EmitLoop(indirect, indirect, OpCodes.Calli);
        EmitLoop(implementation, slot, OpCodes.Callvirt);
        var invoke = module.ImportReference(typeof(Func<int, int, int>).GetMethod("Invoke")!);
        EmitLoop(delegateLoop, invoke, OpCodes.Callvirt);
        var callback = Method(root, "Run", MethodAttributes.Static, module.TypeSystem.Int32, module.TypeSystem.Int32);
        Mark(callback, typeof(ModCallbackAttribute), "score.award.v1");
        var backend = new DotNetModBackend(new DotNetModLimits(1_000_000, TimeSpan.FromSeconds(30)));
        var rules = new ScoreRules(0);
        using var session = new ModSession(typeof(ScoreRules).Assembly)
        {
            GameApi = (_, name, args) => name == "tail-import" && args is [int n] ? n + 7 : throw new UnauthorizedAccessException(name)
        };
        const int depth = 4096;
        foreach (var method in new[] { direct, jump, indirect, slot, delegateLoop })
        {
            var body = Reset();
            if (method.HasThis)
            {
                body.Emit(OpCodes.Newobj, ctor);
            }

            body.Emit(OpCodes.Ldarg_0);
            body.Emit(OpCodes.Ldc_I4_3);
            body.Emit(OpCodes.Tail);
            body.Emit(method.HasThis ? OpCodes.Callvirt : OpCodes.Call, method);
            body.Emit(OpCodes.Ret);
            Compare(method.Name, depth, 3 + 2 * depth);
        }

        // Each return converts through its own CLI intermediate type, even though
        // the outgoing frame no longer exists when the innermost method returns.
        var number = Method(root, "Identity", MethodAttributes.Static, module.TypeSystem.Int32, module.TypeSystem.Int32);
        var identity = number.Body.GetILProcessor();
        identity.Emit(OpCodes.Ldarg_0);
        identity.Emit(OpCodes.Ret);
        foreach (var type in new[] { module.TypeSystem.SByte, module.TypeSystem.UInt16 })
        {
            var outer = Method(root, type.Name, MethodAttributes.Static, type, module.TypeSystem.Int32);
            var body = outer.Body.GetILProcessor();
            body.Emit(OpCodes.Ldarg_0);
            body.Emit(OpCodes.Tail);
            body.Emit(OpCodes.Call, number);
            body.Emit(OpCodes.Ret);
            number = outer;
        }
        var convert = Reset();
        convert.Emit(OpCodes.Ldarg_0);
        convert.Emit(OpCodes.Tail);
        convert.Emit(OpCodes.Call, number);
        convert.Emit(OpCodes.Ret);
        Compare("return conversions", 0x17fff, 65535);
        var il = Reset();
        il.Emit(OpCodes.Jmp, callback);
        session.Reload(new DotNetModBackend(new DotNetModLimits(250, TimeSpan.FromSeconds(30))), Package(Bytes()));
        Reject(() => rules.Award(0), "execution budget of 250 instructions");
        var import = Method(root, "Import", MethodAttributes.Static, module.TypeSystem.Int32, module.TypeSystem.Int32);
        Mark(import, typeof(ModImportAttribute), "tail-import");
        var stub = import.Body.GetILProcessor();
        stub.Emit(OpCodes.Ldc_I4_M1);
        stub.Emit(OpCodes.Ret);
        il = Reset();
        il.Emit(OpCodes.Jmp, import);
        session.Reload(backend, Package(Bytes()));
        if (rules.Award(11) != 18)
        {
            throw new InvalidOperationException("jmp bypassed the game import.");
        }

        il = Reset();
        il.Emit(OpCodes.Jmp, direct);
        Reject(() => session.Reload(backend, Package(Bytes())), "jmp requires identical");
        il = Reset();
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Jmp, callback);
        session.Reload(backend, Package(Bytes()));
        Reject(() => rules.Award(1), "empty evaluation stack");
        il = Reset();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Tail);
        il.Emit(OpCodes.Call, import);
        il.Emit(OpCodes.Nop);
        il.Emit(OpCodes.Ret);
        Reject(() => session.Reload(backend, Package(Bytes())), "immediately followed by ret");
        il = Reset();
        il.Emit(OpCodes.Ldarg_0);
        var call = Instruction.Create(OpCodes.Call, import);
        il.Emit(OpCodes.Br, call);
        il.Emit(OpCodes.Tail);
        il.Append(call);
        il.Emit(OpCodes.Ret);
        Reject(() => session.Reload(backend, Package(Bytes())), "middle of a tail-call");
        il = Reset();
        var tryStart = Instruction.Create(OpCodes.Jmp, callback);
        var finallyStart = Instruction.Create(OpCodes.Endfinally);
        il.Append(tryStart);
        il.Append(finallyStart);
        callback.Body.ExceptionHandlers.Add(new(ExceptionHandlerType.Finally)
        { TryStart = tryStart, TryEnd = finallyStart, HandlerStart = finallyStart });
        Reject(() => session.Reload(backend, Package(Bytes())), "protected region");
        var read = Method(root, "Read", MethodAttributes.Static, module.TypeSystem.Int32, new ByReferenceType(module.TypeSystem.Int32));
        il = read.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldind_I4);
        il.Emit(OpCodes.Ret);
        il = Reset();
        il.Emit(OpCodes.Ldarga, callback.Parameters[0]);
        il.Emit(OpCodes.Tail);
        il.Emit(OpCodes.Call, read);
        il.Emit(OpCodes.Ret);
        session.Reload(backend, Package(Bytes()));
        Reject(() => rules.Award(11), "address into the outgoing frame");
        var forward = Method(root, "ForwardByRef", MethodAttributes.Static, module.TypeSystem.Int32, new ByReferenceType(module.TypeSystem.Int32));
        var forwardIl = forward.Body.GetILProcessor();
        forwardIl.Emit(OpCodes.Ldarg_0);
        forwardIl.Emit(OpCodes.Tail);
        forwardIl.Emit(OpCodes.Call, read);
        forwardIl.Emit(OpCodes.Ret);
        il = Reset();
        il.Emit(OpCodes.Ldarga, callback.Parameters[0]);
        il.Emit(OpCodes.Call, forward);
        il.Emit(OpCodes.Ret);
        Compare("byref into a surviving frame", 253, 253);
        var thrower = Method(root, "Throw", MethodAttributes.Static, module.TypeSystem.Int32);
        var throwing = thrower.Body.GetILProcessor();
        throwing.Emit(OpCodes.Newobj, module.ImportReference(typeof(InvalidOperationException).GetConstructor(Type.EmptyTypes)!));
        throwing.Emit(OpCodes.Throw);
        var through = Method(root, "ThrowThroughTail", MethodAttributes.Static, module.TypeSystem.Int32);
        var relay = through.Body.GetILProcessor();
        relay.Emit(OpCodes.Tail);
        relay.Emit(OpCodes.Call, thrower);
        relay.Emit(OpCodes.Ret);
        il = Reset();
        var result = new VariableDefinition(module.TypeSystem.Int32);
        callback.Body.Variables.Add(result);
        var invokeTry = Instruction.Create(OpCodes.Call, through);
        var handler = Instruction.Create(OpCodes.Pop);
        var exit = Instruction.Create(OpCodes.Ldloc, result);
        il.Append(invokeTry);
        il.Emit(OpCodes.Stloc, result);
        il.Emit(OpCodes.Leave, exit);
        il.Append(handler);
        il.Emit(OpCodes.Ldc_I4, 61);
        il.Emit(OpCodes.Stloc, result);
        il.Emit(OpCodes.Leave, exit);
        il.Append(exit);
        il.Emit(OpCodes.Ret);
        callback.Body.ExceptionHandlers.Add(new(ExceptionHandlerType.Catch)
        {
            CatchType = module.ImportReference(typeof(InvalidOperationException)),
            TryStart = invokeTry,
            TryEnd = handler,
            HandlerStart = handler,
            HandlerEnd = exit
        });
        Compare("exception reaches surviving caller", 0, 61);
        il = Reset();
        il.Emit(OpCodes.Tail);
        il.Emit(OpCodes.Call, module.ImportReference(typeof(string).GetMethod(nameof(string.IsInterned))!));
        il.Emit(OpCodes.Ret);
        Reject(() => session.Reload(backend, Package(Bytes())), "incompatible tail-call return type");
        var fake = new MethodReference("NoSuchOverload", module.TypeSystem.Int32, root);
        fake.Parameters.Add(new(module.TypeSystem.Int32));
        var otherReturn = Method(root, fake.Name, MethodAttributes.Static, module.TypeSystem.String, module.TypeSystem.Int32);
        var otherBody = otherReturn.Body.GetILProcessor();
        otherBody.Emit(OpCodes.Ldstr, "different signature");
        otherBody.Emit(OpCodes.Ret);
        il = Reset();
        il.Emit(OpCodes.Jmp, fake);
        Reject(() => session.Reload(backend, Package(Bytes())), "unresolved jmp destination");
        var denied = Method(root, "Denied", MethodAttributes.Static, module.TypeSystem.Int32, module.TypeSystem.Int32);
        il = denied.Body.GetILProcessor();
        il.Emit(OpCodes.Call, module.ImportReference(typeof(Environment).GetProperty(nameof(Environment.ProcessorCount))!.GetMethod!));
        il.Emit(OpCodes.Ret);
        il = Reset();
        il.Emit(OpCodes.Jmp, denied);
        Reject(() => session.Reload(backend, Package(Bytes())), "unavailable framework call");
        il = Reset();
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Newarr, module.TypeSystem.Int32);
        il.Emit(OpCodes.Ldarg_0);
        var checks = Instruction.Create(OpCodes.No, (byte)6);
        il.Append(checks);
        il.Emit(OpCodes.Ldelem_I4);
        il.Emit(OpCodes.Ret);
        session.Reload(backend, Package(Bytes()));
        if (rules.Award(0) != 0)
        {
            throw new InvalidOperationException("no. ldelem.i4 changed the element value.");
        }

        try { rules.Award(1); throw new InvalidOperationException("no. lost the VM bounds check."); }
        catch (InvalidOperationException ex) when (ex.GetBaseException() is IndexOutOfRangeException) { }
        checks.Operand = (byte)1;
        Reject(() => session.Reload(backend, Package(Bytes())), "invalid no. mask");
        Console.WriteLine($"  tail.call / tail.callvirt / tail.calli / jmp: CLR and VM agree at depth {depth}, budget and invalid transfers checked");

        MethodDefinition Loop(TypeDefinition type, string name, MethodAttributes flags = MethodAttributes.Static) =>
            Method(type, name, flags, module.TypeSystem.Int32, module.TypeSystem.Int32, module.TypeSystem.Int32);

        MethodDefinition Method(TypeDefinition type, string name, MethodAttributes flags, TypeReference result, params TypeReference[] parameters)
        {
            var method = new MethodDefinition(name, MethodAttributes.Public | flags, result);
            foreach (var parameter in parameters)
            {
                method.Parameters.Add(new ParameterDefinition(parameter));
            }

            type.Methods.Add(method);
            return method;
        }

        MethodDefinition Constructor(TypeDefinition type, MethodReference parent)
        {
            var method = Method(type, ".ctor", MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, module.TypeSystem.Void);
            var body = method.Body.GetILProcessor();
            body.Emit(OpCodes.Ldarg_0);
            body.Emit(OpCodes.Call, parent);
            body.Emit(OpCodes.Ret);
            return method;
        }

        void EmitLoop(MethodDefinition method, MethodReference target, OpCode opcode)
        {
            var body = method.Body.GetILProcessor();
            var done = Instruction.Create(OpCodes.Ldarg, method.Parameters[1]);
            body.Emit(OpCodes.Ldarg, method.Parameters[0]);
            body.Emit(OpCodes.Brfalse, done);
            if (method.HasThis)
            {
                body.Emit(OpCodes.Ldarg_0);
            }

            if (method == delegateLoop)
            {
                body.Emit(OpCodes.Ldnull);
                body.Emit(OpCodes.Ldftn, method);
                body.Emit(OpCodes.Newobj, module.ImportReference(typeof(Func<int, int, int>).GetConstructors().Single()));
            }
            body.Emit(OpCodes.Ldarg, method.Parameters[0]);
            body.Emit(OpCodes.Ldc_I4_1);
            body.Emit(OpCodes.Sub);
            if (opcode == OpCodes.Jmp)
            {
                body.Emit(OpCodes.Starg, method.Parameters[0]);
            }

            body.Emit(OpCodes.Ldarg, method.Parameters[1]);
            body.Emit(OpCodes.Ldc_I4_2);
            body.Emit(OpCodes.Add);
            if (opcode == OpCodes.Jmp)
            {
                body.Emit(OpCodes.Starg, method.Parameters[1]);
                body.Emit(OpCodes.Jmp, target);
            }
            else
            {
                if (opcode == OpCodes.Calli)
                {
                    var site = new CallSite(target.ReturnType);
                    foreach (var p in target.Parameters)
                    {
                        site.Parameters.Add(new ParameterDefinition(p.ParameterType));
                    }

                    body.Emit(OpCodes.Ldftn, target);
                    body.Emit(OpCodes.Tail);
                    body.Emit(opcode, site);
                }
                else
                {
                    body.Emit(OpCodes.Tail);
                    body.Emit(opcode, target);
                }
                body.Emit(OpCodes.Ret);
            }
            body.Append(done);
            body.Emit(OpCodes.Ret);
        }

        void Mark(MethodDefinition method, Type type, string id)
        {
            var attribute = new CustomAttribute(module.ImportReference(type.GetConstructor([typeof(string)])!));
            attribute.ConstructorArguments.Add(new(module.TypeSystem.String, id));
            method.CustomAttributes.Add(attribute);
        }

        ILProcessor Reset()
        {
            callback.Body = new MethodBody(callback);
            return callback.Body.GetILProcessor();
        }

        byte[] Bytes()
        {
            using var stream = new MemoryStream();
            assembly.Write(stream);
            return stream.ToArray();
        }
        void Compare(string name, int input, int expected)
        {
            var bytes = Bytes();
            var loader = new AssemblyLoadContext("Tail " + name, isCollectible: true);
            try
            {
                var run = loader.LoadFromStream(new MemoryStream(bytes)).GetType(root.FullName, true)!
                    .GetMethod("Run")!.CreateDelegate<Func<int, int>>();
                var clr = run(input);
                session.Reload(backend, Package(bytes));
                var actual = rules.Award(input);
                if (clr != expected || actual != clr)
                {
                    throw new InvalidOperationException($"Tail transfer mismatch for {name}. CLR {clr}, VM {actual}, expected {expected}.");
                }
            }
            finally { loader.Unload(); }
        }
        static ModPackage Package(byte[] bytes) => new("TailFixture.dll", new Dictionary<string, byte[]> { ["TailFixture.dll"] = bytes });
    }

    private static void Reject(Action action, string diagnostic)
    {
        try { action(); }
        catch (Exception ex) when (ex.ToString().Contains(diagnostic, StringComparison.Ordinal)) { return; }
        throw new InvalidOperationException($"Expected tail transfer rejection containing '{diagnostic}'.");
    }
}
