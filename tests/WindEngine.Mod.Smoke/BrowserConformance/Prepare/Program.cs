using System.Security.Cryptography;
using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;

if (args.Length is not (3 or 4))
{
    throw new ArgumentException("Pass the desktop CoreTests report, published Web site, output directory and optional callback template DLL.");
}

var reference = Path.GetFullPath(args[0]);
var site = Path.GetFullPath(args[1]);
var output = Directory.CreateDirectory(args[2]).FullName;
using var report = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(reference, "summary.json")));
var summary = report.RootElement;
if (summary.GetProperty("suite").GetString() != "CoreTests" || summary.GetProperty("extendedBudget").GetBoolean() ||
    summary.GetProperty("grantedProfile").GetBoolean() || summary.GetProperty("filter").GetString() != "")
{
    throw new ArgumentException("Expected a full desktop default-profile CoreTests report.");
}

var hashes = new Dictionary<string, string>();
foreach (string name in new[] { "CoreTests.dll", "Common.dll" })
{
    byte[] bytes = File.ReadAllBytes(Path.Combine(reference, "assemblies", "CoreTests", name));
    string hash = Convert.ToHexString(SHA256.HashData(bytes));
    if (hash != summary.GetProperty("upstreamSha256").GetProperty(name).GetString())
    {
        throw new InvalidDataException($"Desktop report and snapshot disagree for {name}.");
    }

    hashes[name] = hash;
    File.WriteAllBytes(Path.Combine(output, name), bytes);
}
var wasm = Path.Combine(site, "runtime", "wasm", "bootsharp.wasm");
using (var module = File.OpenRead(wasm))
{
    hashes["bootsharp.wasm"] = Convert.ToHexString(SHA256.HashData(module));
}
// Import the verified player's callback attribute into each adapter. Its original
// guest can have private dependencies that are unrelated to the CoreTests package.
byte[] template;
if (args.Length == 4)
{
    template = File.ReadAllBytes(args[3]);
    hashes["callbackTemplate"] = Convert.ToHexString(SHA256.HashData(template));
}
else
{
    using var staged = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(site, "mods", "leanclr-cases.json")));
    template = staged.RootElement.EnumerateObject().First().Value.GetBytesFromBase64();
}
using var original = AssemblyDefinition.ReadAssembly(new MemoryStream(template));
var originalEntry = original.MainModule.GetType("Entry").Methods.Single(m => m.Name == "Run");
var attribute = originalEntry.CustomAttributes.Single(a => a.AttributeType.FullName == "WindEngine.Mod.ModCallbackAttribute");
if ((string)attribute.ConstructorArguments.Single().Value != "leanclr.case")
{
    throw new InvalidDataException("Invalid callback template.");
}

string sdk = ((AssemblyNameReference)attribute.AttributeType.Scope).FullName;
using var upstream = AssemblyDefinition.ReadAssembly(Path.Combine(output, "CoreTests.dll"));
var methods = upstream.MainModule.GetTypes().SelectMany(t => t.Methods)
    .Where(m => m.CustomAttributes.Any(a => a.AttributeType.FullName == "UnitTestAttribute"))
    .ToDictionary(m => m.FullName, StringComparer.Ordinal);
var cases = new Dictionary<string, byte[]>();
foreach (var line in File.ReadLines(Path.Combine(reference, "cases.jsonl")))
{
    using var row = JsonDocument.Parse(line);
    if (row.RootElement.GetProperty("Status").GetString() != "passed")
    {
        continue;
    }

    string name = row.RootElement.GetProperty("Name").GetString()!;
    var method = methods[name];
    using var adapter = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition("Adapter", original.Name.Version),
        "Adapter", ModuleKind.Dll);
    var module = adapter.MainModule;
    var entryType = new TypeDefinition("", "Entry", TypeAttributes.Public, module.TypeSystem.Object);
    module.Types.Add(entryType);
    var entry = new MethodDefinition("Run", MethodAttributes.Public | MethodAttributes.Static, module.TypeSystem.Void);
    entryType.Methods.Add(entry);
    var callback = new CustomAttribute(module.ImportReference(attribute.Constructor));
    callback.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, "leanclr.case"));
    entry.CustomAttributes.Add(callback);
    var il = entry.Body.GetILProcessor();
    if (!method.IsStatic)
    {
        il.Emit(OpCodes.Newobj, module.ImportReference(method.DeclaringType.Methods.Single(m => m.IsConstructor && !m.IsStatic && !m.HasParameters)));
    }

    il.Emit(OpCodes.Call, module.ImportReference(method));
    il.Emit(OpCodes.Ret);
    using var bytes = new MemoryStream();
    adapter.Write(bytes);
    cases.Add(name, bytes.ToArray());
}
if (cases.Count != summary.GetProperty("summary").GetProperty("passed").GetInt32())
{
    throw new InvalidDataException("The journal and summary contain different numbers of passing cases.");
}

File.WriteAllText(Path.Combine(output, "adapters.json"), JsonSerializer.Serialize(cases));
File.WriteAllText(Path.Combine(output, "inputs.json"), JsonSerializer.Serialize(new
{
    reference,
    desktopHost = summary.GetProperty("host").GetString(),
    revision = summary.GetProperty("revision").GetString(),
    runtime = summary.GetProperty("runtime").GetString(),
    sdk,
    hashes,
    count = cases.Count
}, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"Prepared {cases.Count} adapters using {sdk}.");
