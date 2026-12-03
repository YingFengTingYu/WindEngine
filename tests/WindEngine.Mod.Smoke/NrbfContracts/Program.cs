using Mono.Cecil;
using Mono.Cecil.Cil;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("nrbf.write", "System.String", new[] { "System.String" })]
[assembly: ModHookExport("nrbf.read", "System.String", new[] { "System.String" })]
[assembly: ModHookExport("nrbf.oversized", "System.String", new[] { "System.String" })]

string path = args[0];
byte[] image = File.ReadAllBytes(Path.Combine(path, "LegacyModel.dll"));
using var guest = AssemblyDefinition.ReadAssembly(new MemoryStream(image));
using var adapter = AssemblyDefinition.CreateAssembly(new("Adapter", new Version(1, 0)), "Adapter", ModuleKind.Dll);
var module = adapter.MainModule;
var type = new TypeDefinition("", "Hooks", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed, module.TypeSystem.Object);
module.Types.Add(type);
foreach (var name in new[] { "Write", "Read", "Oversized" })
{
    var method = new MethodDefinition(name, MethodAttributes.Static | MethodAttributes.Public, module.TypeSystem.String);
    type.Methods.Add(method);
    method.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
    var marker = new CustomAttribute(module.ImportReference(typeof(ModCallbackAttribute).GetConstructor([typeof(string)])!));
    marker.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, "nrbf." + name.ToLowerInvariant()));
    method.CustomAttributes.Add(marker);
    var il = method.Body.GetILProcessor();
    il.Emit(OpCodes.Ldarg_0);
    il.Emit(OpCodes.Call, module.ImportReference(guest.MainModule.GetType("LegacyModel").Methods.Single(m => m.Name == name)));
    il.Emit(OpCodes.Ret);
}
using var stream = new MemoryStream();
adapter.Write(stream);
var package = new ModPackage("Adapter.dll", new Dictionary<string, byte[]> { ["Adapter.dll"] = stream.ToArray(), ["LegacyModel.dll"] = image });
using var session = new ModSession(typeof(Program).Assembly);
var backend = new DotNetModBackend();
try { session.Reload(backend, package); throw new InvalidOperationException("Expected default profile to deny BinaryFormatter."); }
catch (Exception ex) when (ex.ToString().Contains("unavailable framework call", StringComparison.Ordinal)) { }
session.Reload(backend.WithMonoCompatibility(), package);

string Invoke(string method, string value)
{
    if (!ModDispatch.TryInvoke("NrbfContracts:nrbf." + method, null, [value], (_, _) => null, out var result))
    {
        throw new InvalidOperationException("No active NRBF mod.");
    }

    return (string)result!;
}
static string Pack(byte[] buffer) => new(Array.ConvertAll(buffer, b => (char)b));
byte[] input = File.ReadAllBytes(Path.Combine(path, "framework.nrbf"));
if (Invoke("read", Pack(input)) != "Framework 测试")
{
    throw new InvalidDataException(".NET Framework graph mismatch");
}

void Reject(string method, string payload, string reason)
{
    try { Invoke(method, payload); }
    catch (Exception error) when (error.ToString().Contains(reason, StringComparison.Ordinal)) { return; }
    throw new InvalidOperationException("Expected NRBF rejection containing " + reason);
}
string altered = Pack(input).Replace("Snapshot", "Forecast", StringComparison.Ordinal);
if (altered == Pack(input))
{
    throw new InvalidDataException("Expected the Snapshot metadata name.");
}

Reject("read", altered, "Unrecognized package NRBF type");
Reject("read", Pack(input[..10]), "EndOfStreamException");
Reject("oversized", "", "NRBF byte limit exceeded");
File.WriteAllBytes(Path.Combine(path, "vm.nrbf"), Array.ConvertAll(Invoke("write", "VM 测试").ToCharArray(), c => (byte)c));
Console.WriteLine("Default profile, unknown type, truncated and oversized streams were rejected.");
Console.WriteLine("VM read .NET Framework's graph and wrote its own stream.");
