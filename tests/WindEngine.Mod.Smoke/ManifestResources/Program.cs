using Fixture;
using Mono.Cecil;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("assets", "System.Int32", ["System.Int32"])]

var host = typeof(Program).Assembly;
var assembly = typeof(Assets).Assembly;
var image = File.ReadAllBytes(assembly.Location);
var linked = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "linked.txt"));
const string entry = "data/AssetRules.dll";
var files = new Dictionary<string, byte[]> { [entry] = image, ["data/linked.txt"] = linked };
var version = assembly.GetName().Version!;
files["AssetFacade.dll"] = Facade("AssetFacade", "AssetForwarder");
files["AssetForwarder.dll"] = Facade("AssetForwarder", "AssetRules");
using var session = new ModSession(host);
var backend = new DotNetModBackend();
session.Reload(backend, new(entry, files));
int Read(int id) => ModDispatch.TryInvoke(host.GetName().Name + ":assets", null, [id],
    (_, _) => throw new InvalidOperationException("Missing callback."), out var result) ? (int)result! : throw new Exception();

using (var facadeStream = new MemoryStream(files["AssetFacade.dll"]))
{
    System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromStream(facadeStream);
}
if (Assets.Read(6) != 3 || Read(6) != 3 || Assets.Read(7) != 2 || Read(7) != 2)
{
    throw new InvalidOperationException("Module lookup, enumeration or reflection identity differs from the CLR.");
}

int expected = Assets.Read(0);
if (expected != 'z' + 'A' || Read(0) != expected || Assets.Read(2) != 2 || Read(2) != 2)
{
    throw new InvalidOperationException("Embedded resource differs from desktop CLR.");
}

if (Read(1) != linked[0])
{
    throw new InvalidOperationException("Linked resource did not resolve relative to its DLL.");
}

if (Read(3) != 'A')
{
    throw new InvalidOperationException("Resource redirection lost its declaring assembly.");
}

try { Read(4); throw new Exception("Default profile accepted a mismatched display name."); }
catch (InvalidOperationException ex) when (ex.GetBaseException() is FileNotFoundException) { }
session.Reload(backend.WithMonoCompatibility(), new(entry, files));
if (Read(4) != 1)
{
    throw new InvalidOperationException("Mono profile could not load the local weak assembly.");
}

try { Read(5); throw new Exception("Mono display-name binding ignored a strong token mismatch."); }
catch (InvalidOperationException ex) when (ex.GetBaseException() is FileNotFoundException) { }
files["data/linked.txt"] = [0];
session.Reload(backend, new(entry, files));
try { Read(1); throw new Exception("Corrupt linked file was accepted."); }
catch (InvalidOperationException ex) when (ex.GetBaseException() is FileLoadException) { }
files.Remove("data/linked.txt");
files["linked.txt"] = linked;
session.Reload(backend, new(entry, files));
try { Read(1); throw new Exception("Resource resolved outside its DLL directory."); }
catch (InvalidOperationException ex) when (ex.GetBaseException() is FileNotFoundException) { }
files["AssetForwarder.dll"] = Facade("AssetForwarder", "AssetFacade");
session.Reload(backend, new(entry, files));
try { Read(3); throw new Exception("Cyclic resource redirection was accepted."); }
catch (InvalidOperationException ex) when (ex.GetBaseException() is FileLoadException) { }
Console.WriteLine($"Embedded resource CLR/VM = {expected}, linked file = {linked[0]}, hash and package-relative lookup verified.");

byte[] Facade(string name, string target)
{
    using var definition = AssemblyDefinition.CreateAssembly(new(name, version), name + ".dll", ModuleKind.Dll);
    var reference = new AssemblyNameReference(target, version);
    definition.MainModule.AssemblyReferences.Add(reference);
    definition.MainModule.Resources.Add(new AssemblyLinkedResource("Fixture.Icons", ManifestResourceAttributes.Public, reference));
    using var stream = new MemoryStream();
    definition.Write(stream);
    return stream.ToArray();
}
