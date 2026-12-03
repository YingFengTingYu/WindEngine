using DependencyDispatch;
using DependencyDispatchGuest;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("dependency-dispatch", "System.Int32", ["System.Int32"])]

var host = typeof(Program).Assembly;
var assemblies = new[] { typeof(Awards).Assembly, typeof(Scores).Assembly };
var files = assemblies.ToDictionary(assembly => Path.GetFileName(assembly.Location), assembly => File.ReadAllBytes(assembly.Location));
using var session = new ModSession(host);
session.Reload(new DotNetModBackend(), new ModPackage(Path.GetFileName(assemblies[0].Location), files));

(string Name, int Expected)[] cases = [
    ("static method concrete parameter", 11),
    ("static method generic parameter", 20),
    ("generic type concrete parameter", 32),
    ("generic type generic parameter", 40),
    ("explicit implementation concrete parameter", 53),
    ("explicit implementation generic parameter", 60),
    ("implicit implementation concrete parameter", 74),
    ("implicit implementation generic parameter", 80),
    ("nested type override concrete parameter", 135),
    ("nested type override generic parameter", 140),
    ("mixed parameters with generic second", 116),
    ("mixed parameters with generic first", 126),
    ("override specializing a generic base parameter", 161),
    ("implementation specializing an inherited interface parameter", 171),
    ("delegates to nested type overloads", 275),
    ("removal distinguishes nested type overloads", 135),
    ("function pointers distinguish static overloads", 32),
    ("class override reordering the first generic parameter", 210),
    ("class override reordering the second generic parameter", 200)
];
string hook = host.GetName().Name + ":dependency-dispatch";
bool passed = true;
for (int test = 0; test < cases.Length; test++)
{
    var (name, expected) = cases[test];
    int clr = Awards.Evaluate(test);
    if (!ModDispatch.TryInvoke(hook, null, [test], (_, _) => throw new InvalidOperationException("Missing callback."), out var result))
    {
        throw new InvalidOperationException("Missing mod hook.");
    }

    int vm = (int)result!;
    Console.WriteLine($"{name}: CLR {clr}, VM {vm}");
    passed &= clr == expected && vm == expected;
}

if (!passed)
{
    throw new InvalidOperationException("Package-local method dispatch differs from CLR.");
}
