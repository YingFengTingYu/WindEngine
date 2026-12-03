using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("calli.test", "System.Int32", new string[0])]

if (args.Length != 1)
{
    throw new ArgumentException("Pass the directory containing the two upstream calli fixture DLLs.");
}

string[] programs = ["CalliTests", "CalliILTests"];
string[][] cases = [
    ["SharedSuite", "Managed", "ManagedVariance", "ManagedRef", "ManagedGeneric", "FromHandle", "GenericCaller",
     "StructReturn", "RefReturn", "Mixed", "Collect", "StackRoot", "Exception", "BadTarget", "NullTarget", "WrongSignature"],
    ["Instance", "ExplicitThis", "Virtual", "ValueThis", "BoxedVirtual", "NullThis"]
];
var images = programs.ToDictionary(name => name + ".dll", name => File.ReadAllBytes(Path.Combine(args[0], name + ".dll")));
foreach (var image in images)
{
    Console.WriteLine($"{image.Key} SHA256 {Convert.ToHexString(SHA256.HashData(image.Value))}");
}

var backend = new DotNetModBackend().WithExplicitGarbageCollection();
using var session = new ModSession(typeof(Program).Assembly);
int failed = 0;
for (int group = 0; group < programs.Length; group++)
{
    string name = programs[group];
    var bytes = images[name + ".dll"];
    var oracle = AssemblyLoadContext.Default.LoadFromStream(new MemoryStream(bytes)).GetType(name + ".Program", true)!;
    using var metadata = AssemblyDefinition.ReadAssembly(new MemoryStream(bytes));
    var type = metadata.MainModule.GetType(oracle.FullName!);
    foreach (var member in cases[group])
    {
        try
        {
            var test = type.Methods.Single(m => m.Name == member && m.IsStatic && !m.HasParameters);
            // These upstream contracts deliberately use invalid addresses or signatures. Only the
            // VM runs them and must let the upstream method catch its specified exception.
            bool invalid = member is "BadTarget" or "NullTarget" or "WrongSignature";
            int expected = invalid ? 42 : (int?)oracle.GetMethod(member, BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null) ?? 42;
            images["Adapter.dll"] = Adapter(test);
            session.Reload(backend, new ModPackage("Adapter.dll", images));
            if (!ModDispatch.TryInvoke("CalliContracts:calli.test", null, [], (_, _) => -1, out var actual) ||
                !Equals(expected, actual) || expected != 42)
            {
                throw new InvalidOperationException($"CLR {expected}, VM {actual}");
            }

            string outcome = invalid ? "VM caught the expected exception" :
                            test.ReturnType.MetadataType == MetadataType.Void ? "upstream assertions passed on CLR and VM" : $"CLR = VM = {expected}";
            Console.WriteLine($"{name}.{member}: {outcome}");
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"{name}.{member}: {error.GetBaseException().Message}");
            failed++;
        }
    }
}
return failed == 0 ? 0 : 1;

static byte[] Adapter(MethodDefinition test)
{
    using var adapter = AssemblyDefinition.CreateAssembly(new("Adapter", new Version(1, 0)), "Adapter", ModuleKind.Dll);
    var module = adapter.MainModule;
    var type = new TypeDefinition("", "Entry", Mono.Cecil.TypeAttributes.Public, module.TypeSystem.Object);
    module.Types.Add(type);
    var run = new MethodDefinition("Run", Mono.Cecil.MethodAttributes.Static | Mono.Cecil.MethodAttributes.Public, module.TypeSystem.Int32);
    type.Methods.Add(run);
    var marker = new CustomAttribute(module.ImportReference(typeof(ModCallbackAttribute).GetConstructor([typeof(string)])!));
    marker.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, "calli.test"));
    run.CustomAttributes.Add(marker);
    var il = run.Body.GetILProcessor();
    il.Emit(OpCodes.Call, module.ImportReference(test));
    if (test.ReturnType.MetadataType == MetadataType.Void)
    {
        il.Emit(OpCodes.Ldc_I4, 42);
    }

    il.Emit(OpCodes.Ret);
    using var stream = new MemoryStream();
    adapter.Write(stream);
    return stream.ToArray();
}
