using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("linked.award", "System.String", ["System.Int32"])]
[assembly: ModHookExport("linked.bonus", "System.Int32", ["System.Int32"])]
[assembly: ModHookExport("linked.reflect", "System.Int32", [])]
[assembly: ModHookExport("linked.content", "System.Int32", [])]

const string directory = "mods/score/";
const string manifest = "LinkedScores.dll";
const string dependency = "RewardRules.dll";
const string resource = "awards.txt";
const string entry = directory + manifest;

string fixture = args[0];
string child = args[1];
if (args.Length == 3)
{
    Expect(args[2], RuntimeInformation.ProcessArchitecture.ToString(), "player architecture");
}
string childPath = directory + child;
var files = new Dictionary<string, byte[]>
{
    [childPath] = File.ReadAllBytes(Path.Combine(fixture, child)),
    [entry] = File.ReadAllBytes(Path.Combine(fixture, manifest)),
    [directory + dependency] = File.ReadAllBytes(Path.Combine(fixture, dependency)),
    [directory + resource] = File.ReadAllBytes(Path.Combine(fixture, resource)),
    [resource] = [0]
};
VerifyMetadata(files[entry], files[childPath]);

var host = typeof(Program).Assembly;
using var session = new ModSession(host);
var backend = new DotNetModBackend();
session.Reload(backend, new(entry, files));
Expect(1, Invoke<int>("linked.reflect"), "linked reflection");
Expect(67, Invoke<int>("linked.content"), "content next to the manifest");
Expect("13/33/3/1/coins", Invoke<string>("linked.award", 3), "first award");
Expect("17/43/7/2/coins", Invoke<string>("linked.award", 4), "second award");
Expect(150, Invoke<int>("linked.bonus", 5), "linked callback wraps the gameplay hook");

var originalChild = files[childPath];
files.Remove(childPath);
files.Add(child, originalChild);
Reject<FileNotFoundException>("child exists only at the package root");
Expect(150, Invoke<int>("linked.bonus", 5), "missing child preserves the running mod");

files.Remove(child);
files[childPath] = [.. originalChild, 0x5a];
Reject<FileLoadException>("valid child image with a different manifest hash");
Expect(150, Invoke<int>("linked.bonus", 5), "bad hash preserves the running mod");

files[childPath] = originalChild;
session.Reload(backend, new(entry, files));
Expect(1, Invoke<int>("linked.reflect"), "linked reflection after reload");
Expect("13/33/3/1/coins", Invoke<string>("linked.award", 3), "initializers and closed generic state after reload");
Expect(142, Invoke<int>("linked.bonus", 5), "linked callback after reload");
Console.WriteLine($"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture} / {child}: linked mod gameplay passed.");

T Invoke<T>(string hook, params object?[] arguments)
{
    var key = host.GetName().Name + ":" + hook;
    if (!ModDispatch.TryInvoke(key, null, arguments, (_, values) => 100 + (int)values[0]!, out var result))
    {
        throw new InvalidOperationException($"Missing callback for '{hook}'.");
    }
    return ModDispatch.ReadResult<T>(result, key);
}

void Reject<T>(string scenario) where T : Exception
{
    try
    {
        session.Reload(backend, new(entry, files));
    }
    catch (Exception error) when (error.GetBaseException() is T)
    {
        return;
    }
    throw new InvalidOperationException($"Reload accepted {scenario}.");
}

void VerifyMetadata(byte[] manifestBytes, byte[] childBytes)
{
    using var manifestImage = new PEReader(new MemoryStream(manifestBytes));
    using var childImage = new PEReader(new MemoryStream(childBytes));
    var manifestMetadata = manifestImage.GetMetadataReader();
    var childMetadata = childImage.GetMetadataReader();
    Expect(true, manifestMetadata.IsAssembly, "manifest Assembly row");
    Expect(false, childMetadata.IsAssembly, "child Assembly row");
    var linked = manifestMetadata.AssemblyFiles.Select(manifestMetadata.GetAssemblyFile).Single(file => file.ContainsMetadata);
    Expect(child, manifestMetadata.GetString(linked.Name), "metadata-bearing File row");
    Expect(true, !linked.HashValue.IsNil && manifestMetadata.GetBlobBytes(linked.HashValue).Length > 0, "nonempty File hash");
    var content = manifestMetadata.AssemblyFiles.Select(manifestMetadata.GetAssemblyFile).Single(file => !file.ContainsMetadata);
    Expect(resource, manifestMetadata.GetString(content.Name), "resource-only File row");
}

static void Expect<T>(T expected, T actual, string scenario)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
    {
        throw new InvalidOperationException($"{scenario}: expected {expected}, got {actual}.");
    }
}
