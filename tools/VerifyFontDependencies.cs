// Run from the repository root after restoring src/WindEngine.
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.RegularExpressions;

string project = Path.Combine("src", "WindEngine");
using var assets = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(project, "obj", "project.assets.json")));
var root = assets.RootElement;
var target = root.GetProperty("targets").EnumerateObject().First().Value;
var packages = target.EnumerateObject().ToDictionary(p => p.Name.Split('/')[0], StringComparer.OrdinalIgnoreCase);
var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
Visit("StbTrueTypeSharp");
Visit("StbImageSharp");
Visit("ZstdSharp.Port");

var fontFile = new Regex(@"^(?:.*Font|StbGlyph|TrueType|Cff2|ColorGlyph|TiffGlyph|SvgGlyph|OpenType|EmbeddedBitmapStrikes|" +
    @"Bidi|Unicode|IndicVowelConstraints|DictionaryLineBreaks|CachedStringInfo|EngineTextResources|" +
    @"TextLayout|TextHitMap|TextFeatureRange|PreparedTextRun|VerticalText)", RegexOptions.CultureInvariant);
var interop = new Regex(@"\b(?:DllImport|LibraryImport|NativeLibrary|UnmanagedCallersOnly)(?:Attribute)?\b|delegate\s*\*\s*unmanaged|\b(?:ZLibStream|GZipStream|DeflateStream)\b");
var sources = new[] { "Graphics", "Resources" }
    .SelectMany(directory => Directory.EnumerateFiles(Path.Combine(project, directory), "*.cs"))
    .Where(file => fontFile.IsMatch(Path.GetFileName(file))).ToArray();
foreach (string file in sources)
    if (interop.IsMatch(File.ReadAllText(file)))
        throw new InvalidOperationException($"Native interop in font source {file}.");

Console.WriteLine($"PASS font interop checks for {sources.Length} source files and packages ({string.Join(", ", visited)}).");

void Visit(string name)
{
    if (!visited.Add(name)) return;
    var package = packages[name];
    var metadata = root.GetProperty("libraries").GetProperty(package.Name);
    string packagePath = metadata.GetProperty("path").GetString();
    string directory = root.GetProperty("packageFolders").EnumerateObject()
        .Select(p => Path.Combine(p.Name, packagePath)).First(Directory.Exists);
    foreach (var entry in metadata.GetProperty("files").EnumerateArray())
    {
        string file = entry.GetString();
        if (file.StartsWith("native/") || file.Contains("/native/") || Regex.IsMatch(file, @"\.(?:so(?:\.\d+)*|dylib|a|lib)$"))
            throw new InvalidOperationException($"Native asset {name}/{file}.");
        if (!file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) continue;
        using var stream = File.OpenRead(Path.Combine(directory, file));
        using var pe = new PEReader(stream);
        if (!pe.HasMetadata) throw new InvalidOperationException($"Unmanaged binary {name}/{file}.");
        var reader = pe.GetMetadataReader();
        if (reader.MethodDefinitions.Any(h => (reader.GetMethodDefinition(h).Attributes & MethodAttributes.PinvokeImpl) != 0)
            || reader.TypeReferences.Any(h => reader.GetString(reader.GetTypeReference(h).Name) == "NativeLibrary"))
            throw new InvalidOperationException($"Native interop in {name}/{file}.");
    }
    if (package.Value.TryGetProperty("dependencies", out var dependencies))
        foreach (var dependency in dependencies.EnumerateObject()) Visit(dependency.Name);
}
