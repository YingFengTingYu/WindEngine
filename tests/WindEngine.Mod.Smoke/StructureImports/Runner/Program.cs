using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.InteropServices;
using Mono.Cecil;
using StructImportGuest;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("struct-import", "System.Int32", ["System.Int32"])]
[assembly: ModHookExport("struct-internal", "System.Int32", ["System.Int32"])]
[assembly: ModHookExport("reference-import", "System.Int32", ["System.Int32"])]
[assembly: ModHookExport("reference-widths", "System.Int32", [])]

var guest = typeof(Awards).Assembly;
var host = Assembly.GetExecutingAssembly();
var bytes = File.ReadAllBytes(guest.Location);
const string library = "windengine_abi_fixture";
const string internalType = "StructImportGuest.Awards/InternalMethods";
NativeLibrary.SetDllImportResolver(guest, (name, _, _) => name == library ? NativeLibrary.Load(Path.GetFullPath(args[0])) : 0);
string assembly = guest.FullName!;
var packed = DotNetModAbiType.Struct(assembly, "StructImportGuest.Packed", 7,
    new("Tag", typeof(byte), 0), new("Count", typeof(int), 1), new("Delta", typeof(short), 5));
var totals = DotNetModAbiType.Struct(assembly, "StructImportGuest.Totals", 16,
    new("Count", typeof(int), 0), new("Total", typeof(double), 8));
var backend = Backend(packed);
var package = Package(bytes);
bool returnWrongType = false;
using var session = new ModSession(host) { GameApi = (_, id, values) => Invoke(id, values) };
session.Reload(backend, package);
foreach (int input in new[] { -111, 0, 26 })
{
    int expected = Awards.Evaluate(input);
    int actual = Dispatch(input);
    int internalResult = Dispatch(input, "struct-internal");
    if (actual != expected || internalResult != expected)
    {
        throw new Exception($"Input {input}: native CLR {expected}, interpreted P/Invoke {actual}, internal call {internalResult}.");
    }

    Console.WriteLine($"Input {input}: native CLR, interpreted P/Invoke and interpreted internal call returned {actual}.");
}

void RejectReload(DotNetModBackend binding, ModPackage image, string message)
{
    try { session.Reload(binding, image); }
    catch (Exception e) when (e.ToString().Contains(message, StringComparison.Ordinal))
    {
        if (Dispatch(3) != Awards.Evaluate(3) || Dispatch(3, "struct-internal") != Awards.Evaluate(3))
        {
            throw new Exception("Failed import validation replaced the old session.");
        }

        return;
    }
    throw new Exception("Expected load rejection: " + message);
}

RejectReload(new DotNetModBackend().WithOptionalPInvokes(), package, "Unregistered native/runtime import");
RejectReload(new DotNetModBackend(NativeImports(packed)).WithOptionalPInvokes(), package, "Unregistered native/runtime import");
var otherVersion = new AssemblyName(assembly) { Version = new Version(2, 0, 0, 0) };
RejectReload(new DotNetModBackend([.. NativeImports(packed), .. InternalImports(otherVersion.FullName, packed)]), package, "Unregistered native/runtime import");
RejectReload(Backend(DotNetModAbiType.Struct(assembly, packed.TypeName, 8,
    new("Tag", typeof(byte), 0), new("Count", typeof(int), 2), new("Delta", typeof(short), 6))), package, "ABI layout mismatch");
RejectReload(Backend(DotNetModAbiType.Struct(assembly, packed.TypeName, 7,
    new("Tag", typeof(byte), 0), new("Count", typeof(uint), 1), new("Delta", typeof(short), 5))), package, "ABI layout mismatch");
RejectReload(Backend(DotNetModAbiType.Struct("Other, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null", packed.TypeName, 7,
    new("Tag", typeof(byte), 0), new("Count", typeof(int), 1), new("Delta", typeof(short), 5))), package, "Unregistered native/runtime import");
var wrongInternalLayout = DotNetModAbiType.Struct(assembly, packed.TypeName, 7,
    new("Tag", typeof(byte), 0), new("Count", typeof(uint), 1), new("Delta", typeof(short), 5));
RejectReload(new DotNetModBackend([.. NativeImports(packed), .. InternalImports(assembly, wrongInternalLayout)]), package, "ABI layout mismatch");
RejectModified(module => module.GetType(packed.TypeName).Fields[1].MarshalInfo = new MarshalInfo(NativeType.I4), "ABI layout mismatch");
RejectModified(module => Method(module, internalType, "Adjust").Parameters[0].ParameterType = new ByReferenceType(module.GetType(packed.TypeName)), "Unregistered native/runtime import");
RejectModified(module => Method(module, internalType, "Summarize").ReturnType = new ByReferenceType(module.GetType(totals.TypeName)), "Unregistered native/runtime import");
RejectModified(module => Method(module, internalType, "Adjust").Parameters[0].IsOut = true, "require by-value input parameters");
RejectModified(module => Method(module, internalType, "Adjust").MethodReturnType.MarshalInfo = new MarshalInfo(NativeType.Struct), "Unregistered native/runtime import");
RejectModified(module => Method(module, internalType, "Adjust").IsUnmanaged = true, "Unregistered native/runtime import");
RejectModified(module => Method(module, "StructImportGuest.Awards", "Adjust").IsPreserveSig = false, "require PreserveSig");
RejectModified(module => Method(module, "StructImportGuest.Awards", "Adjust").PInvokeInfo.SupportsLastError = true, "Unregistered native/runtime import");
using (var metadata = AssemblyDefinition.ReadAssembly(new MemoryStream(bytes, writable: false)))
{
    var declaration = Method(metadata.MainModule, internalType, "Adjust");
    if (!declaration.IsInternalCall || declaration.IsPInvokeImpl || declaration.IsPreserveSig)
    {
        throw new Exception("Expected a managed internal call without PreserveSig or an ImplMap.");
    }
}
Expect<ArgumentException>(() => DotNetModAbiType.Struct(assembly, "Overlap", 4,
    new("I", typeof(int), 0), new("F", typeof(float), 0)));
Expect<ArgumentException>(() => DotNetModAbiType.Struct(assembly, "Pointer", 8, new DotNetModAbiField("P", typeof(nint), 0)));
Expect<ArgumentException>(() => packed.CreateValue(new byte[8]));
returnWrongType = true;
Expect<InvalidCastException>(() => Dispatch(0));
Expect<InvalidCastException>(() => Dispatch(0, "struct-internal"));
returnWrongType = false;
using (var denied = new ModSession(host))
{
    denied.Reload(backend, package);
    foreach (string hook in new[] { "struct-import", "struct-internal" })
    {
        try { Dispatch(0, hook); throw new Exception("The callback succeeded without game API permission."); }
        catch (Exception error) when (error.GetBaseException().Message.Contains("has not granted", StringComparison.Ordinal)) { }
    }
}
if (Dispatch(3) != Awards.Evaluate(3) || Dispatch(3, "struct-internal") != Awards.Evaluate(3))
{
    throw new Exception("Failed callback damaged another session.");
}

Console.WriteLine("By-value copies, exact layout and identity, import metadata, rollback of both hooks, and session grants passed.");
ReferenceProbe.Verify(host, Path.GetFullPath(args[0]));

void RejectModified(Action<ModuleDefinition> change, string message)
{
    using var input = new MemoryStream(bytes, writable: false);
    using var modified = AssemblyDefinition.ReadAssembly(input);
    change(modified.MainModule);
    using var output = new MemoryStream();
    modified.Write(output);
    RejectReload(backend, Package(output.ToArray()), message);
}

static MethodDefinition Method(ModuleDefinition module, string type, string name) =>
    module.GetType(type).Methods.Single(m => m.Name == name);

DotNetModBackend Backend(DotNetModAbiType input) => new([.. NativeImports(input), .. InternalImports(assembly, packed)]);

DotNetModImport[] NativeImports(DotNetModAbiType input) => [
    DotNetModImport.PInvoke(library, "score", "physics.score", typeof(int), typeof(int)),
    DotNetModImport.PInvokeWithLayout(library, "adjust", "physics.adjust", input, input, typeof(int), totals),
    DotNetModImport.PInvokeWithLayout(library, "summarize", "physics.summarize", totals, input, input)];

DotNetModImport[] InternalImports(string owner, DotNetModAbiType input) => [
    DotNetModImport.InternalCall(owner, internalType, "Score", "runtime.score", typeof(int), typeof(int)),
    DotNetModImport.InternalCallWithLayout(owner, internalType, "Adjust", "runtime.adjust", input, input, typeof(int), totals),
    DotNetModImport.InternalCallWithLayout(owner, internalType, "Summarize", "runtime.summarize", totals, input, input)];

ModPackage Package(byte[] data) => new("StructImportGuest.dll", new Dictionary<string, byte[]> { ["StructImportGuest.dll"] = data });

int Dispatch(int input, string hook = "struct-import") => ModDispatch.TryInvoke(host.GetName().Name + ":" + hook, null, [input], (_, _) => null, out var result)
    ? (int)result! : throw new Exception("The guest hook was not active.");

object Invoke(string id, object?[] values)
{
    if (id is "physics.score" or "runtime.score" && values is [int valueToScore])
    {
        return valueToScore + 1;
    }

    if (id is "physics.adjust" or "runtime.adjust" && values is [DotNetModStructValue a, int extra, DotNetModStructValue b] && a.Layout == packed && b.Layout == totals)
    {
        if (returnWrongType)
        {
            return b;
        }

        if (BinaryPrimitives.ReadInt32LittleEndian(b.Bytes[4..]) != 0)
        {
            throw new Exception("Dirty input padding.");
        }

        var result = a.Bytes.ToArray();
        result[0]++;
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(1), BinaryPrimitives.ReadInt32LittleEndian(a.Bytes[1..]) + extra + BinaryPrimitives.ReadInt32LittleEndian(b.Bytes));
        BinaryPrimitives.WriteInt16LittleEndian(result.AsSpan(5), (short)(BinaryPrimitives.ReadInt16LittleEndian(a.Bytes[5..]) + (short)BinaryPrimitives.ReadDoubleLittleEndian(b.Bytes[8..])));
        return packed.CreateValue(result);
    }
    if (id is "physics.summarize" or "runtime.summarize" && values is [DotNetModStructValue first, DotNetModStructValue second])
    {
        var result = new byte[totals.Size];
        result.AsSpan().Fill(255);
        BinaryPrimitives.WriteInt32LittleEndian(result, BinaryPrimitives.ReadInt32LittleEndian(first.Bytes[1..]) + BinaryPrimitives.ReadInt32LittleEndian(second.Bytes[1..]));
        BinaryPrimitives.WriteDoubleLittleEndian(result.AsSpan(8), BinaryPrimitives.ReadInt16LittleEndian(first.Bytes[5..]) + BinaryPrimitives.ReadInt16LittleEndian(second.Bytes[5..]) + 0.5);
        var value = totals.CreateValue(result);
        result.AsSpan().Clear();
        if (BinaryPrimitives.ReadInt32LittleEndian(value.Bytes[4..]) != 0)
        {
            throw new Exception("Dirty return padding.");
        }

        return value;
    }
    throw new Exception("Unexpected ABI game call.");
}

static void Expect<T>(Action action) where T : Exception
{
    try { action(); }
    catch (Exception e) when (e.GetBaseException() is T) { return; }
    throw new Exception($"Expected {typeof(T).Name}.");
}
