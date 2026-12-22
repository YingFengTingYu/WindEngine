using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Mono.Cecil;

// Audio banks, media and offline conversion tools belong to the consuming project.
// Check tools/ as well as lib/, which is the only tree visible to the API snapshot.
internal static class AudioPackageContract
{
    private const string Runtime = "WindEngine.Audio.Interactive";

    internal static void Verify(string id, XElement metadata, ZipArchive archive)
    {
        foreach (var dependency in metadata.Descendants().Where(e => e.Name.LocalName == "dependency"))
            if (id != Runtime || (string?)dependency.Attribute("id") != "WindEngine")
                throw new InvalidDataException($"Unexpected audio package dependency in {id}: {dependency}");

        HashSet<string> binaries = id == Runtime
            ? [$"lib/netstandard2.1/{Runtime}.dll", $"lib/net8.0/{Runtime}.dll", $"lib/net10.0/{Runtime}.dll"]
            : [$"tools/net10.0/{Runtime}.dll", $"tools/net10.0/{id}.dll"];
        HashSet<string> files = ["_rels/.rels", "[Content_Types].xml", "LICENSE", "README.md", id + ".nuspec", ".signature.p7s"];
        if (id != Runtime) files.Add($"buildTransitive/{id}.targets");
        foreach (var entry in archive.Entries)
        {
            string path = entry.FullName;
            if (files.Remove(path) || Regex.IsMatch(path, @"^package/services/metadata/core-properties/[a-zA-Z0-9_-]+\.psmdcp\z"))
                continue;
            if (!binaries.Remove(path)) throw new InvalidDataException($"Unexpected audio package file in {id}: {path}");
            using var data = new MemoryStream();
            using (var source = entry.Open()) source.CopyTo(data);
            data.Position = 0;
            using var module = ModuleDefinition.ReadModule(data);
            if (module.Assembly.Name.Name + ".dll" != entry.Name || module.HasResources || module.HasModuleReferences)
                throw new InvalidDataException($"Unexpected assembly, embedded resources or native imports in {path}.");
            foreach (var reference in module.AssemblyReferences)
            {
                string name = reference.Name;
                if (name == "netstandard" || name.StartsWith("System.", StringComparison.Ordinal) ||
                    (module.Assembly.Name.Name == Runtime ? name == "WindEngine" : name is Runtime or "WindEngine.Build.Abstractions"))
                    continue;
                throw new InvalidDataException($"Unexpected audio assembly dependency in {path}: {name}");
            }
        }
        if (binaries.Count != 0) throw new InvalidDataException($"Missing audio assemblies: {string.Join(", ", binaries)}");
    }
}
