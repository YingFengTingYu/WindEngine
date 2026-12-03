using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using QuestPack;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("quest.catalog", "System.String", ["System.String", "System.Int32"])]

if (args.Length != 2) throw new ArgumentException("Expected pinned framework DLL directory and output directory.");
var directory = Directory.CreateDirectory(args[1]);
var guest = typeof(CatalogQuery).Assembly.Location;
var player = Assembly.GetExecutingAssembly();
var guestBytes = File.ReadAllBytes(guest);
using var session = new ModSession(player);
session.Reload(new DotNetModBackend(new DotNetModLimits(5_000_000, TimeSpan.FromSeconds(15))),
    new("AssemblyTypes.dll", new Dictionary<string, byte[]> { ["AssemblyTypes.dll"] = guestBytes }));
var rows = new List<object>();
int failures = 0;
foreach (var input in Directory.GetFiles(args[0], "*.dll").Order(StringComparer.Ordinal))
{
    var name = AssemblyName.GetAssemblyName(input);
    var clrAssembly = Assembly.Load(name);
    using var metadata = System.Reflection.Metadata.MetadataReaderProvider.FromMetadataImage(ReadMetadata(input));
    var reader = metadata.GetMetadataReader();
    if (reader.GetGuid(reader.GetModuleDefinition().Mvid) != clrAssembly.ManifestModule.ModuleVersionId)
        throw new InvalidOperationException($"Desktop CLR uses different framework bytes for {name.Name}.");
    for (int view = 0; view != 3; view++)
    {
        var expected = CatalogQuery.Inspect(name.FullName, view);
        string actual;
        try
        {
            if (!ModDispatch.TryInvoke(player.GetName().Name + ":quest.catalog", null, [name.FullName, view],
                (_, _) => throw new InvalidOperationException("Missing mod hook."), out var value))
                throw new InvalidOperationException("Missing mod session.");
            actual = (string)value!;
        }
        catch (Exception ex) { actual = ex.GetBaseException().ToString(); }
        bool matched = string.Equals(expected, actual, StringComparison.Ordinal);
        if (!matched)
        {
            failures++;
            File.WriteAllText(Path.Combine(directory.FullName, $"{name.Name}.{view}.clr.log"), expected);
            File.WriteAllText(Path.Combine(directory.FullName, $"{name.Name}.{view}.wind.log"), actual);
        }
        rows.Add(new { assembly = name.Name, mvid = clrAssembly.ManifestModule.ModuleVersionId, view, matched,
            partialLoad = expected.StartsWith(nameof(ReflectionTypeLoadException) + Environment.NewLine, StringComparison.Ordinal),
            outputLines = expected.Count(c => c == '\n'), sha256 = Hash(Encoding.UTF8.GetBytes(expected)) });
    }
}
File.WriteAllText(Path.Combine(directory.FullName, "catalog.json"), JsonSerializer.Serialize(new
{
    guestSha256 = Hash(guestBytes), backendSha256 = Hash(File.ReadAllBytes(typeof(DotNetModBackend).Assembly.Location)), failures, rows
}, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"Matched {rows.Count - failures} of {rows.Count} framework assembly views.");
return failures == 0 ? 0 : 1;

static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
static System.Collections.Immutable.ImmutableArray<byte> ReadMetadata(string file)
{
    using var image = File.OpenRead(file);
    using var pe = new System.Reflection.PortableExecutable.PEReader(image);
    return pe.GetMetadata().GetContent();
}
