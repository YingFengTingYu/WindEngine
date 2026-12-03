using System.Security.Cryptography;
using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;

if (args.Length != 4)
{
    throw new ArgumentException("Pass the entry-scope TSV, original contract DLL directory, published Web site and output directory.");
}

var (selector, source, site, output) = (args[0], args[1], args[2], args[3]);
var lines = File.ReadAllLines(selector);
if (lines[0] != "suite\tid\tsha256" || lines.Length != 99)
{
    throw new InvalidDataException("Expected 98 entries from CoreClrOracle/entry-scope.py --list.");
}

var rows = lines.Skip(1).Select(line => line.Split('\t')).ToArray();
if (rows.Any(row => row.Length != 3) || rows.Select(row => row[1]).Distinct().Count() != rows.Length)
{
    throw new InvalidDataException("Invalid or duplicate contract IDs.");
}

using var staged = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(site, "mods", "leanclr-cases.json")));
using var template = AssemblyDefinition.ReadAssembly(new MemoryStream(staged.RootElement.EnumerateObject().First().Value.GetBytesFromBase64()));
var templateEntry = template.MainModule.GetType("Entry").Methods.Single(m => m.Name == "Run");
var callback = templateEntry.CustomAttributes.Single(a => a.AttributeType.FullName == "WindEngine.Mod.ModCallbackAttribute");
if ((string)callback.ConstructorArguments.Single().Value != "leanclr.case")
{
    throw new InvalidDataException("The published player callback template has the wrong hook.");
}

string sdk = ((AssemblyNameReference)callback.AttributeType.Scope).FullName;
byte[] common = File.ReadAllBytes(Path.Combine(site, "mods", "Common.dll"));
using var wasm = File.OpenRead(Path.Combine(site, "runtime", "wasm", "bootsharp.wasm"));
string wasmSha = Convert.ToHexString(SHA256.HashData(wasm));
var json = new JsonSerializerOptions { WriteIndented = true };
foreach (var group in rows.GroupBy(row => row[1].EndsWith("::TestVarargsRejected", StringComparison.Ordinal) ? "ApiVarargs" : row[0]))
{
    string suite = group.Select(row => row[0]).Distinct().Single(), assemblyName = "ManagedNet10." + suite;
    var dll = File.ReadAllBytes(Path.Combine(source, suite, assemblyName + ".dll"));
    using var original = AssemblyDefinition.ReadAssembly(new MemoryStream(dll));
    string sha = Hash(dll);
    if (original.Name.Name != assemblyName || group.Any(row => row[2] != sha))
    {
        throw new InvalidDataException("Original assembly identity or SHA-256 differs: " + assemblyName);
    }

    string directory = Directory.CreateDirectory(Path.Combine(output, group.Key)).FullName;
    var adapters = new Dictionary<string, byte[]>();
    var receipts = new List<object>();
    var type = original.MainModule.GetType(assemblyName + ".Program");
    foreach (var row in group)
    {
        string name = row[1], method = name.Split("::").Last();
        if (name != type.FullName + "::" + method)
        {
            throw new InvalidDataException("Unexpected declaring type: " + name);
        }

        var target = type.Methods.Single(m => m.Name == method && m.IsStatic && !m.HasParameters &&
                    !m.HasGenericParameters && m.ReturnType.MetadataType == MetadataType.Void);
        byte[] adapter = MakeAdapter(callback, target);
        adapters.Add(name, adapter);
        receipts.Add(new { name, suite, method, sha256 = sha, adapterSha256 = Hash(adapter), metadataToken = target.MetadataToken.ToInt32() });
    }
    File.WriteAllBytes(Path.Combine(directory, "CoreTests.dll"), dll);
    File.WriteAllBytes(Path.Combine(directory, "Common.dll"), common);
    var adapterBytes = JsonSerializer.SerializeToUtf8Bytes(adapters);
    File.WriteAllBytes(Path.Combine(directory, "adapters.json"), adapterBytes);
    File.WriteAllText(Path.Combine(directory, "methods.json"), JsonSerializer.Serialize(receipts, json));
    var hashes = new Dictionary<string, string>
    {
        ["CoreTests.dll"] = sha,
        ["Common.dll"] = Hash(common),
        ["bootsharp.wasm"] = wasmSha,
        ["adapters.json"] = Hash(adapterBytes)
    };
    File.WriteAllText(Path.Combine(directory, "inputs.json"), JsonSerializer.Serialize(new
    {
        revision = "9a8ce810b75da72cc0c0e55c2c21480f9287c64c",
        sdk,
        suite,
        assembly = original.Name.FullName,
        callback = "leanclr.case",
        profile = "default",
        maximumInstructions = 1_000_000,
        maximumDurationMs = 1_000,
        count = adapters.Count,
        hashes
    }, json));
    Console.WriteLine($"{group.Key}: {adapters.Count} callbacks into {original.Name.FullName}");
}

static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

static byte[] MakeAdapter(CustomAttribute template, MethodDefinition target)
{
    using var adapter = AssemblyDefinition.CreateAssembly(new("Adapter", new Version(1, 0)), "Adapter", ModuleKind.Dll);
    var module = adapter.MainModule;
    var host = new TypeDefinition("", "Entry", TypeAttributes.Public, module.TypeSystem.Object);
    var run = new MethodDefinition("Run", MethodAttributes.Public | MethodAttributes.Static, module.TypeSystem.Void);
    module.Types.Add(host);
    host.Methods.Add(run);
    var callback = new CustomAttribute(module.ImportReference(template.Constructor));
    callback.ConstructorArguments.Add(new(module.TypeSystem.String, "leanclr.case"));
    run.CustomAttributes.Add(callback);
    var body = run.Body.GetILProcessor();
    body.Emit(OpCodes.Call, module.ImportReference(target));
    body.Emit(OpCodes.Ret);
    using var result = new MemoryStream();
    adapter.Write(result, new WriterParameters { DeterministicMvid = true, Timestamp = 0 });
    return result.ToArray();
}
