using Mono.Cecil;
using Mono.Cecil.Cil;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("task.contract", "System.Int32", ["System.Int32"])]
[assembly: ModHookExport("binary.write", "System.String", [])]
[assembly: ModHookExport("binary.read", "System.Int32", ["System.String"])]

var dll = typeof(AsyncCases).Assembly.Location;
var name = Path.GetFileName(dll);
var package = new ModPackage(name, new Dictionary<string, byte[]> { [name] = File.ReadAllBytes(dll) });
using var session = new ModSession(typeof(Program).Assembly);
var backend = new DotNetModBackend(new DotNetModLimits(25_000, TimeSpan.FromSeconds(3)));
session.Reload(backend, package);
var clrWire = BinaryWireContracts.Write();
if (!ModDispatch.TryInvoke("Runner:binary.write", null, [], (_, _) => null, out var encoded) || encoded is not string vmWire ||
    !Convert.FromBase64String(vmWire).AsSpan().SequenceEqual(Convert.FromBase64String(clrWire)) ||
    !ModDispatch.TryInvoke("Runner:binary.read", null, [clrWire], (_, _) => null, out var decoded) ||
    (int)decoded! != BinaryWireContracts.Read(vmWire))
{
    throw new Exception("CLR/VM binary interchange failed.");
}

Console.WriteLine($"Binary interchange matched {decoded} bytes in both directions.");
if (AsyncCases.Run(3) != Call(3) || AsyncCases.Run(7) != Call(7) || AsyncCases.Run(8) != Call(8) ||
    AsyncCases.Run(10) != Call(10) || AsyncCases.Run(11) != Call(11) || AsyncCases.Run(12) != Call(12) || AsyncCases.Run(13) != Call(13))
{
    throw new Exception("Awaiter faults, cancellation or default values differed from the CLR.");
}

if (Call(0) != 27 || Call(1) != 12 || Call(2) != 123 || Call(3) != 3 || Call(6) != 123 || Call(2) != 42 ||
    Call(7) != 0 || Call(8) != 8 || Call(9) != 9)
{
    throw new Exception("The guest's continuation order, captured state or exception did not match.");
}

Reject(4, "no runnable producer");
Reject(5, "execution budget");
Reject(14, "Memory stream exceeds the mod size limit");
Reject(15, "Encoded string exceeds the mod size limit");
session.Reload(backend, package);
if (Call(2) != 0 || Call(0) != 27)
{
    throw new Exception("Old continuations crossed reload.");
}

using (var guest = AssemblyDefinition.ReadAssembly(dll))
{
    var cases = guest.MainModule.GetType(nameof(AsyncCases));
    var run = cases.Methods.Single(m => m.Name == nameof(AsyncCases.Run));
    run.Body = new MethodBody(run);
    var il = run.Body.GetILProcessor();
    il.Emit(OpCodes.Ldarg_0);
    il.Emit(OpCodes.Call, cases.Methods.Single(m => m.Name == nameof(AsyncCases.ExternalScheduler)));
    il.Emit(OpCodes.Ret);
    using var image = new MemoryStream();
    guest.Write(image);
    try
    {
        session.Reload(backend, new ModPackage(name, new Dictionary<string, byte[]> { [name] = image.ToArray() }));
        throw new Exception("Unexpectedly allowed host Task.Run.");
    }
    catch (Exception e) when (e.ToString().Contains("unavailable framework call", StringComparison.Ordinal) &&
        e.ToString().Contains("System.Threading.Tasks.Task::Run", StringComparison.Ordinal))
    { }

    run.Body = new MethodBody(run);
    il = run.Body.GetILProcessor();
    il.Emit(OpCodes.Arglist);
    il.Emit(OpCodes.Pop);
    il.Emit(OpCodes.Ldc_I4_0);
    il.Emit(OpCodes.Ret);
    using var malformed = new MemoryStream();
    guest.Write(malformed);
    try
    {
        session.Reload(backend, new ModPackage(name, new Dictionary<string, byte[]> { [name] = malformed.ToArray() }));
        throw new Exception("Accepted arglist in a fixed-argument method.");
    }
    catch (Exception e) when (e.ToString().Contains("unsupported IL operation 'arglist'", StringComparison.Ordinal)) { }
}
VarargIl.Run(dll, session, backend, Call, Reject);
Console.WriteLine("Nested awaits, FIFO yield, CLR fault/token parity, callback return, no-producer waits, budget, reload and managed variable arguments passed.");

int Call(int mode) => ModDispatch.TryInvoke("Runner:task.contract", null, [mode], (_, _) => null, out var result)
    ? (int)result! : throw new Exception("No active mod.");
void Reject(int mode, string reason)
{
    try { Call(mode); }
    catch (Exception error) when (error.ToString().Contains(reason, StringComparison.Ordinal)) { return; }
    throw new Exception("Expected mod failure: " + reason);
}
