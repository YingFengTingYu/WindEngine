using System.Runtime.Loader;
using Mono.Cecil;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("reflection.interface-map", "System.String", ["System.Int32"])]
[assembly: ModHookExport("reflection.quest-text", "System.String", ["System.Int32"])]

string[] cases =
[
    "inherited overloads, override and explicit implementation",
    "interface method and target method invocation",
    "inherited private implementation",
    "root slot implemented by the most specific default interface body",
    "derived interface's own slots and explicit default body",
    "nonvirtual interface methods excluded",
    "closed generic overloads with equal substituted signatures",
    "method generic definition and bound invocation",
    "covariance across class hierarchy",
    "open generic class with projected interface",
    "open generic class with inherited projected interface",
    "struct interface call",
    "static virtual interface slots after instance slots",
    "abstract class and abstract target slot",
    "empty interface",
    "struct copies, defaults, boxing, arrays and byref fields",
    "interface as receiver",
    "null argument before interface receiver validation",
    "non-interface argument",
    "missing interface",
    "unbound interface definition on a closed class",
    "unbound interface definition on an open class",
    "unrelated open parameters with the same position",
    "generic parameter receiver before null argument validation",
    "generic array adapter interface",
    "nonimplementing framework receiver",
    "abstract class with a missing interface implementation",
    "ambiguous default interface bodies",
    "reabstracted default interface body",
    "interface receiver before non-interface argument validation",
    "multidimensional array map inherits System.Array targets",
    "array adapter accepts covariant elements in an invariant interface",
    "array adapter accepts signed and unsigned equivalents",
    "array adapter rejects char to ushort",
    "array adapter accepts nested framework reference covariance",
    "array adapter accepts an enum and its underlying type",
    "framework numeric explicit and default virtual implementations",
    "framework enum inherits System.Enum targets",
    "nested generic framework value type target",
    "open framework class with projected interface",
    "guest override of a framework class slot through contravariance",
    "closed framework interface delegate identity and invocation"
];

string assemblyName = Path.GetFileName(typeof(InterfaceMapCases).Assembly.Location);
byte[] bytes = FixtureImage(typeof(InterfaceMapCases).Assembly.Location);
var context = new AssemblyLoadContext("interface-map-oracle", isCollectible: true);
var clr = context.LoadFromStream(new MemoryStream(bytes)).GetType(nameof(InterfaceMapCases))!
    .GetMethod(nameof(InterfaceMapCases.Run))!.CreateDelegate<Func<int, string>>();
using var session = new ModSession(typeof(Program).Assembly);
var backend = new DotNetModBackend(new DotNetModLimits(500_000, TimeSpan.FromSeconds(3)));
var package = new ModPackage(assemblyName, new Dictionary<string, byte[]>
{
    [assemblyName] = bytes, ["quest.txt"] = "Collect a medal"u8.ToArray()
});
session.Reload(backend, package);

for (int i = 0; i < cases.Length; i++)
{
    string expected = clr(i);
    if (!ModDispatch.TryInvoke("InterfaceMap:reflection.interface-map", null, [i], (_, _) => null, out var result))
    {
        throw new Exception("No active mod.");
    }

    if (result is not string actual || actual != expected)
    {
        throw new Exception($"{cases[i]} differs from the CLR.\nCLR: {expected}\nVM: {result}");
    }

    Console.WriteLine($"{cases[i]} | {expected}");
}

Console.WriteLine($"All {cases.Length} interface map observations matched the CLR.");
if (ReadQuest(0) != nameof(File.ReadAllText)) throw new Exception("Expected file method metadata.");
for (int mode = 1; mode <= 2; mode++)
{
    try { ReadQuest(mode); }
    catch (Exception error) when (error.GetBaseException().Message.Contains("System.IO.File::ReadAllText", StringComparison.Ordinal))
    {
        continue;
    }
    throw new Exception($"File read {mode} succeeded without the package filesystem.");
}
session.Reload(backend.WithPackageFileSystem(), package);
if (ReadQuest(1) != "Collect a medal" || ReadQuest(2) != "Collect a medal") throw new Exception("Expected the quest text from the mod package.");
Console.WriteLine("PASS reflected file reads and delegates honor the active game's package filesystem binding.");
context.Unload();

static string ReadQuest(int mode) => ModDispatch.TryInvoke("InterfaceMap:reflection.quest-text", null, [mode],
    (_, _) => null, out var result) ? (string)result! : throw new Exception("No active mod.");

static byte[] FixtureImage(string path)
{
    // The C# compiler requires these abstract method declarations. The CLR loader
    // also accepts the abstract types without them, exposing the unresolved slots.
    using var module = ModuleDefinition.ReadModule(path);
    var types = module.GetType(nameof(InterfaceMapCases)).NestedTypes;
    foreach (var name in new[] { "MissingAbstractHandler", "ConflictingDefaultHandler", "ReabstractedDefaultHandler" })
    {
        var type = types.Single(t => t.Name == name);
        type.Methods.Remove(type.Methods.Single(m => m.IsAbstract));
    }

    using var image = new MemoryStream();
    module.Write(image);
    return image.ToArray();
}
