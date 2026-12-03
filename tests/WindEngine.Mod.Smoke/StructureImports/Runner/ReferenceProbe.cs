using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.InteropServices;
using Mono.Cecil;
using Mono.Cecil.Cil;
using ReferenceImportGuest;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;
using static WindEngine.Mod.DotNet.DotNetModAbiType;

internal static class ReferenceProbe
{
    internal static void Verify(Assembly host, string nativePath)
    {
        var guest = typeof(ReferenceRules).Assembly;
        const string library = "windengine_abi_fixture";
        NativeLibrary.SetDllImportResolver(guest, (name, _, _) => name == library ? NativeLibrary.Load(nativePath) : 0);
        var bytes = File.ReadAllBytes(guest.Location);
        var package = Package(bytes);
        var record = Struct(guest.FullName!, "ReferenceImportGuest.Record", 16,
            new("Count", typeof(int), 0), new("Total", typeof(double), 8));
        var bindings = new[] {
            Bind("Alias", typeof(int), Ref(typeof(int)), In(typeof(int)), Out(typeof(int))),
            Bind("Mix", typeof(int), Ref(record), Ref(typeof(int)), In(record), Out(record)),
            Bind("Overlap", typeof(int), Ref(typeof(int)), Ref(typeof(byte))),
            Bind("Failure", typeof(void), Ref(typeof(int)), Out(typeof(int))),
            Bind("Widths", typeof(void), Ref(typeof(sbyte)), Ref(typeof(short)), Ref(typeof(ushort)), Ref(typeof(uint)),
                Ref(typeof(long)), Ref(typeof(ulong)), Ref(typeof(float)), Ref(typeof(double)))
        };
        var backend = new DotNetModBackend(bindings);
        DotNetModReference? escaped = null, escapedFailure = null;
        bool checkedThread = false;
        int overlapCalls = 0;
        using var session = new ModSession(host) { GameApi = (_, id, args) => Invoke(id, args) };
        session.Reload(backend, package);
        foreach (int input in new[] { -111, 0, 26 })
        {
            int expected = ReferenceRules.NativeExpected(input), actual = Run(input);
            if (expected != actual) throw new Exception($"Reference input {input}: CLR+C {expected}, guest {actual}.");
            Console.WriteLine($"Reference input {input}: CLR+C and managed internal calls returned {actual}.");
            CheckExpired(escaped!);
            CheckExpired(escapedFailure!);
        }
        if (ReferenceRules.ExpectedWidths() != 255 ||
            !ModDispatch.TryInvoke(host.GetName().Name + ":reference-widths", null, [], (_, _) => null, out var widths) || (int)widths! != 255)
            throw new Exception("Numeric reference widths differed from CLR+C.");
        Console.WriteLine("Numeric references retained all 10 registered scalar types, including 64-bit integers beyond double precision.");

        var wrongDirection = (DotNetModImport[])bindings.Clone();
        wrongDirection[0] = Bind("Alias", typeof(int), Ref(typeof(int)), Ref(typeof(int)), Out(typeof(int)));
        var wrongScalar = (DotNetModImport[])bindings.Clone();
        wrongScalar[2] = Bind("Overlap", typeof(int), Ref(typeof(int)), Ref(typeof(sbyte)));
        RejectLoad(new DotNetModBackend(wrongDirection), package);
        RejectLoad(new DotNetModBackend(wrongScalar), package);
        RejectLoad(new DotNetModBackend(bindings.Skip(1).ToArray()).WithOptionalPInvokes(), package);
        RejectAddress((_, il, op) => il.InsertBefore(op, il.Create(OpCodes.Readonly)));
        RejectAddress((module, _, op) => op.Operand = module.TypeSystem.UInt32);
        RejectAddress((module, _, _) => module.GetType("ReferenceImportGuest.Overlay").Fields.Single(f => f.Name == "Whole").IsInitOnly = true);
        RejectAddress((module, il, _) =>
        {
            var address = il.Body.Instructions.Single(op => op.OpCode == OpCodes.Ldflda && op.Operand is FieldReference { Name: "Middle" });
            address.Operand = new FieldReference("Whole", module.TypeSystem.Byte, module.GetType("ReferenceImportGuest.Overlay"));
        });
        using (var stream = new MemoryStream(bytes))
        using (var image = AssemblyDefinition.ReadAssembly(stream))
        {
            // Run the native oracle entry as guest IL to verify that optional P/Invokes cannot admit byref.
            var rules = image.MainModule.GetType(typeof(ReferenceRules).FullName!);
            var hook = rules.Methods.Single(m => m.Name == "Evaluate");
            var marker = hook.CustomAttributes.Single(a => a.AttributeType.Name == nameof(ModCallbackAttribute));
            hook.CustomAttributes.Remove(marker);
            rules.Methods.Single(m => m.Name == "NativeExpected").CustomAttributes.Add(marker);
            using var output = new MemoryStream();
            image.Write(output);
            RejectLoad(backend.WithOptionalPInvokes(), Package(output.ToArray()));
        }
        Expect<ArgumentException>(() => DotNetModImport.PInvokeWithLayout(library, "alias_slots", "Alias", typeof(void), Ref(typeof(int))));
        Expect<ArgumentException>(() => Bind("Invalid", Ref(typeof(int))));
        Expect<ArgumentException>(() => Ref(typeof(string)));
        Expect<ArgumentException>(() => Out(typeof(bool)));
        Expect<ArgumentException>(() => In(Ref(typeof(int))));
        using (var denied = new ModSession(host))
        {
            denied.Reload(backend, package);
            try { Run(0); throw new Exception("Callback succeeded without a game API."); }
            catch (Exception e) when (e.GetBaseException().Message.Contains("has not granted", StringComparison.Ordinal)) { }
        }
        Console.WriteLine("In/out access, live aliases, subfield overlap, writes on throw, callback expiry, thread affinity, grants and reload rollback passed.");

        ModPackage Package(byte[] image) => new("ReferenceImportGuest.dll", new Dictionary<string, byte[]> { ["ReferenceImportGuest.dll"] = image });
        int Run(int seed) => ModDispatch.TryInvoke(host.GetName().Name + ":reference-import", null, [seed], (_, _) => null, out var result)
            ? (int)result! : throw new Exception("Reference hook missing.");
        DotNetModImport Bind(string method, DotNetModAbiType result, params DotNetModAbiType[] parameters) =>
            DotNetModImport.InternalCallWithLayout(guest.FullName!, "ReferenceImportGuest.ReferenceRules/Runtime", method, method, result, parameters);
        void RejectLoad(DotNetModBackend candidate, ModPackage image)
        {
            try { session.Reload(candidate, image); }
            catch (Exception e) when (e.ToString().Contains("Unregistered native/runtime import", StringComparison.Ordinal))
            {
                if (Run(3) != ReferenceRules.NativeExpected(3)) throw new Exception("Rejected reference binding replaced the live hook.");
                return;
            }
            throw new Exception("Invalid reference signature loaded.");
        }
        void RejectAddress(Action<ModuleDefinition, ILProcessor, Instruction> change)
        {
            using var input = new MemoryStream(bytes);
            using var image = AssemblyDefinition.ReadAssembly(input);
            var run = image.MainModule.GetType(typeof(ReferenceRules).FullName!).Methods.Single(m => m.Name == "Run");
            var element = run.Body.Instructions.First(op => op.OpCode == OpCodes.Ldelema);
            change(image.MainModule, run.Body.GetILProcessor(), element);
            using var output = new MemoryStream();
            image.Write(output);
            using var invalid = new ModSession(host) { GameApi = (_, id, args) => Invoke(id, args) };
            invalid.Reload(backend, Package(output.ToArray()));
            int calls = overlapCalls;
            Expect<InvalidCastException>(() =>
            {
                try { Run(0); }
                catch (Exception error) when (error.GetBaseException() is InvalidCastException e) { throw e; }
            });
            if (overlapCalls != calls) throw new Exception("The host received an invalid writable address.");
        }
        object? Invoke(string id, object?[] args)
        {
            var first = (DotNetModReference)args[0]!;
            var second = (DotNetModReference)args[1]!;
            if (escaped != null) CheckExpired(escaped);
            escaped = first;
            switch (id)
            {
                case "Alias":
                    var last = (DotNetModReference)args[2]!;
                    Expect<InvalidOperationException>(() => second.Value = 25);
                    Expect<InvalidOperationException>(() => _ = last.Value);
                    Expect<InvalidCastException>(() => first.Value = (short)25);
                    if (!checkedThread)
                    {
                        Task.Run(() => CheckExpired(first)).GetAwaiter().GetResult();
                        checkedThread = true;
                    }
                    if ((int)second.Value! == 12345678) return first.Value;
                    first.Value = (int)first.Value! + 2;
                    last.Value = (int)second.Value! * 3;
                    args[0] = null; // Expiration must survive mutation of the host argument array.
                    return (int)first.Value! + (int)second.Value!;
                case "Mix":
                    var reader = (DotNetModReference)args[2]!;
                    var destination = (DotNetModReference)args[3]!;
                    byte[] whole = ((DotNetModStructValue)first.Value!).Bytes.ToArray();
                    BinaryPrimitives.WriteInt32LittleEndian(whole, BinaryPrimitives.ReadInt32LittleEndian(whole) + 7);
                    first.Value = record.CreateValue(whole);
                    second.Value = (int)second.Value! + 2;
                    var observed = ((DotNetModStructValue)reader.Value!).Bytes.ToArray();
                    BinaryPrimitives.WriteInt32LittleEndian(observed, BinaryPrimitives.ReadInt32LittleEndian(observed) * 2);
                    BinaryPrimitives.WriteDoubleLittleEndian(observed.AsSpan(8), BinaryPrimitives.ReadDoubleLittleEndian(observed.AsSpan(8)) + 0.5);
                    destination.Value = record.CreateValue(observed);
                    return BinaryPrimitives.ReadInt32LittleEndian(((DotNetModStructValue)first.Value!).Bytes)
                        + BinaryPrimitives.ReadInt32LittleEndian(((DotNetModStructValue)reader.Value!).Bytes);
                case "Overlap":
                    overlapCalls++;
                    first.Value = (int)first.Value! + 257;
                    second.Value = (byte)((byte)second.Value! ^ 90);
                    return first.Value;
                case "Failure":
                    first.Value = (int)first.Value! + 13;
                    second.Value = (int)first.Value! * 3;
                    escapedFailure = second;
                    throw new InvalidOperationException("after writes");
                case "Widths":
                    var refs = Array.ConvertAll(args, v => (DotNetModReference)v!);
                    refs[0].Value = (sbyte)((sbyte)refs[0].Value! + 1);
                    refs[1].Value = (short)((short)refs[1].Value! + 2);
                    refs[2].Value = (ushort)((ushort)refs[2].Value! + 3);
                    refs[3].Value = (uint)refs[3].Value! + 4U;
                    refs[4].Value = (long)refs[4].Value! - 5L;
                    refs[5].Value = (ulong)refs[5].Value! + 6UL;
                    refs[6].Value = (float)refs[6].Value! + 0.5f;
                    refs[7].Value = (double)refs[7].Value! - 0.25;
                    return null;
                default: throw new Exception(id);
            }
        }
    }

    private static void CheckExpired(DotNetModReference reference)
    {
        Expect<InvalidOperationException>(() => _ = reference.Value);
        Expect<InvalidOperationException>(() => reference.Value = 1);
    }

    private static void Expect<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception($"Expected {typeof(T).Name}.");
    }
}
