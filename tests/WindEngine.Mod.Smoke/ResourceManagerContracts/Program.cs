using System.Globalization;
using System.Resources;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("resource.verify", "System.Void", new string[0])]
[assembly: ModHookExport("resource.satellite", "System.Void", new[] { "System.Boolean" })]

if (args is ["--resource-table", var output])
{
    using var writer = new ResourceWriter(output);
    writer.AddResource("Text", "raw string");
    writer.AddResource("Null", (string)null);
    writer.AddResource("Number", 42);
    writer.AddResourceData("Opaque", "System.Version, System.Private.CoreLib", [1, 2, 3]);
    return;
}

if (args is not [var mode, var root, var entry]) throw new ArgumentException("Expected mode, guest directory and entry image.");
CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr-CA");
var directory = Path.GetFullPath(root);
var images = Directory.EnumerateFiles(directory, "*.dll", SearchOption.AllDirectories)
    .Where(path => !Path.GetFileName(path).StartsWith("WindEngine.", StringComparison.Ordinal)).ToArray();
var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
var foreignFiles = new Dictionary<string, byte[]>(StringComparer.Ordinal);
foreach (string path in images)
{
    var relative = Path.GetRelativePath(directory, path).Replace(Path.DirectorySeparatorChar, '/');
    if (mode == "no-default-satellite" && relative.StartsWith("fr/CaseGuest.", StringComparison.Ordinal)) continue;
    if (mode == "single-satellite" && relative.StartsWith("fr-CA/", StringComparison.Ordinal)) continue;
    string packageRoot = mode == "wrong-path" && relative.StartsWith("fr", StringComparison.Ordinal) ? "outside/" : "mods/";
    var package = mode == "foreign-package" && relative.EndsWith(".resources.dll", StringComparison.Ordinal) ? foreignFiles : files;
    package.Add(packageRoot + relative, File.ReadAllBytes(path));
}

var assembly = typeof(Program).Assembly;
var backend = new DotNetModBackend().WithConsole(Console.Out, Console.Error);
if (foreignFiles.Count != 0)
{
    string library = "library/CaseGuest.dll";
    foreignFiles.Add(library, File.ReadAllBytes(Path.Combine(directory, "CaseGuest.dll")));
    files.Remove("mods/CaseGuest.dll");
    backend = backend.WithLibraries(new ModPackage(library, foreignFiles));
}
using var session = new ModSession(assembly);
session.Reload(backend, new("mods/" + entry, files));
bool reflectSatellites = mode is "single-satellite" or "multiple-satellites";
string hook = reflectSatellites ? "resource.satellite" : "resource.verify";
object[] arguments = reflectSatellites ? [mode == "multiple-satellites"] : [];
if (!ModDispatch.TryInvoke(assembly.GetName().Name + ":" + hook, null, arguments, (_, _) => throw new Exception(), out _))
    throw new InvalidOperationException("The resource callback was not registered.");
