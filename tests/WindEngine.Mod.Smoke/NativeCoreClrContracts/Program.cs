using System.Security.Cryptography;
using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;

if (args is not [var shared, var original, var snapshot, var dest])
{
    throw new ArgumentException("Pass the shared adapter directory, original DLL directory, aggregate.json and output directory.");
}

Directory.CreateDirectory(dest);
File.Copy(Path.Combine(original, "LICENSE"), Path.Combine(dest, "LICENSE"), overwrite: true);
var suites = new Dictionary<string, int> { ["Smoke"] = 77, ["GcContracts"] = 15, ["ApiContracts"] = 6 };
using var baseline = JsonDocument.Parse(File.ReadAllBytes(snapshot));
var cases = new List<object>();
foreach (var (suite, count) in suites)
{
    string owner = "ManagedNet10." + suite, type = owner + ".Program";
    var source = Path.Combine(original, suite, owner + ".dll");
    var bytes = File.ReadAllBytes(source);
    string digest = Hash(bytes);
    if (digest != baseline.RootElement.GetProperty("guestSha256").GetProperty(suite).GetString())
    {
        throw new InvalidDataException($"Pinned original bytes changed: {suite}");
    }

    using var guest = AssemblyDefinition.ReadAssembly(new MemoryStream(bytes));
    if (guest.Name.Name != owner)
    {
        throw new InvalidDataException("Unexpected original assembly identity: " + guest.Name);
    }

    var definition = guest.MainModule.GetType(type);
    var inventory = definition.Methods.Where(m => m.IsStatic && !m.HasParameters && !m.HasGenericParameters &&
        m.ReturnType.MetadataType == MetadataType.Void && m.Name.StartsWith("Test", StringComparison.Ordinal) &&
        (suite == "Smoke" ? m.IsPrivate : m.IsPublic)).Select(m => m.Name).ToHashSet(StringComparer.Ordinal);
    string[] groups = suite == "ApiContracts" ? [suite, "ApiVarargs"] : [suite];
    var adapters = groups.SelectMany(group => JsonSerializer.Deserialize<Dictionary<string, string>>(
        File.ReadAllBytes(Path.Combine(shared, group, "adapters.json")))!).ToDictionary();
    if (adapters.Count != count || inventory.Count != count)
    {
        throw new InvalidDataException($"Unexpected selector count in {suite}.");
    }

    File.WriteAllBytes(Path.Combine(dest, owner + ".dll"), bytes);
    foreach (var (selector, encoded) in adapters.OrderBy(pair => pair.Key, StringComparer.Ordinal))
    {
        var originalAdapter = Convert.FromBase64String(encoded);
        using var adapter = AssemblyDefinition.ReadAssembly(new MemoryStream(originalAdapter));
        var callback = adapter.MainModule.Types.SelectMany(t => t.Methods)
            .Single(m => m.CustomAttributes.Any(a => a.AttributeType.FullName == "WindEngine.Mod.ModCallbackAttribute"));
        var calls = callback.Body.Instructions.Where(i => i.OpCode == OpCodes.Call).Select(i => (MethodReference)i.Operand).ToArray();
        if (calls is not [var call] || call.DeclaringType.FullName != type || call.DeclaringType.Scope is not AssemblyNameReference scope ||
            scope.FullName != guest.Name.FullName || !inventory.Remove(call.Name) || call.HasThis || call.HasParameters ||
            call.ReturnType.MetadataType != MetadataType.Void)
        {
            throw new InvalidDataException("Unexpected upstream adapter body: " + callback.FullName);
        }

        int index = cases.Count;
        int marker = 530_000 + index, repeat = 21_000 + index;
        var hook = callback.CustomAttributes.Single(a => a.AttributeType.FullName == "WindEngine.Mod.ModCallbackAttribute");
        if (hook.ConstructorArguments.Count != 1 || (string)hook.ConstructorArguments[0].Value != "leanclr.case")
        {
            throw new InvalidDataException("Unexpected callback contract.");
        }

        hook.ConstructorArguments[0] = new(adapter.MainModule.TypeSystem.String, "score.award.v1");
        var flag = new FieldDefinition("completed", FieldAttributes.Private | FieldAttributes.Static, adapter.MainModule.TypeSystem.Boolean);
        callback.DeclaringType.Fields.Add(flag);
        callback.ReturnType = adapter.MainModule.TypeSystem.Int32;
        callback.Parameters.Add(new ParameterDefinition("points", ParameterAttributes.None, adapter.MainModule.TypeSystem.Int32));
        callback.Body = new MethodBody(callback);
        var il = callback.Body.GetILProcessor();
        var later = il.Create(OpCodes.Ldc_I4, repeat);
        il.Emit(OpCodes.Ldsfld, flag);
        il.Emit(OpCodes.Brtrue, later);
        il.Emit(OpCodes.Call, call);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Stsfld, flag);
        il.Emit(OpCodes.Ldc_I4, marker);
        il.Emit(OpCodes.Ret);
        il.Append(later);
        il.Emit(OpCodes.Ret);
        string name = type + "::" + call.Name;
        if (selector != name)
        {
            throw new InvalidDataException("Shared selector disagrees with original call: " + selector);
        }

        string filename = $"adapter-{index:D2}.dll";
        using var stream = new MemoryStream();
        adapter.Write(stream, new WriterParameters { DeterministicMvid = true, Timestamp = 0 });
        var output = stream.ToArray();
        File.WriteAllBytes(Path.Combine(dest, filename), output);
        cases.Add(new
        {
            name,
            suite,
            method = call.Name,
            sha256 = digest,
            assembly = guest.Name.FullName,
            originalFile = owner + ".dll",
            adapter = filename,
            adapterAssembly = adapter.Name.FullName,
            adapterSha256 = Hash(output),
            sourceAdapterSha256 = Hash(originalAdapter),
            marker,
            repeat
        });
    }
    if (inventory.Count != 0)
    {
        throw new InvalidDataException("Missing selectors: " + string.Join(", ", inventory));
    }
}
File.WriteAllText(Path.Combine(dest, "manifest.json"), JsonSerializer.Serialize(cases, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"Verified {cases.Count} upstream calls and wrote score callbacks.");
static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
