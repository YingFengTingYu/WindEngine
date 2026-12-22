using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Mono.Cecil;

if (args is not [("verify" or "snapshot"), var feed, var baseline, ..] ||
    args.Length > 4 || args.Length == 4 && (args[3] != "--subset" || args[0] != "verify"))
{
    Console.Error.WriteLine("Usage: PackageContracts verify <feed> <baseline> [--subset] | snapshot <feed> <empty-directory>");
    return 2;
}

bool writing = args[0] == "snapshot";
if (writing && Directory.CreateDirectory(baseline).EnumerateFileSystemInfos().Any())
    throw new InvalidOperationException("Generate into an empty directory and review the changes before replacing the baseline.");
var missing = Directory.GetFiles(baseline, "*.txt").Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
var packages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
// Pair actual assembly references with grants of internal access. The public API comparison
// cannot detect a call from one package to a changed internal method in another package.
var grants = new HashSet<(string Owner, string Friend)>();
var references = new HashSet<(string Owner, string Friend)>();
int assemblies = 0;
bool failed = false;
foreach (string file in Directory.EnumerateFiles(feed, "WindEngine.*.nupkg").Order(StringComparer.Ordinal))
{
    using var zip = ZipFile.OpenRead(file);
    var spec = zip.Entries.Single(e => !e.FullName.Contains('/') && e.Name.EndsWith(".nuspec", StringComparison.Ordinal));
    using var stream = spec.Open();
    var metadata = XDocument.Load(stream).Root!.Elements().Single(e => e.Name.LocalName == "metadata");
    string id = metadata.Elements().Single(e => e.Name.LocalName == "id").Value;
    if (!Regex.IsMatch(id, @"^WindEngine(?:\.[A-Za-z0-9_-]+)*$") || !packages.Add(id))
        throw new InvalidDataException($"Invalid or repeated package {id}.");
    if (id is "WindEngine.Audio.Interactive" or "WindEngine.Audio.Interactive.Build")
        AudioPackageContract.Verify(id, metadata, zip);
    string filename = id + ".txt";
    string path = Path.Combine(baseline, filename);
    var lines = new List<string> { "# " + id };
    var modules = zip.Entries.Where(entry => Regex.IsMatch(entry.FullName, @"^(lib|ref)/[^/]+/[^/]+\.dll$"))
        .GroupBy(entry => entry.Name).OrderBy(group => group.Key, StringComparer.Ordinal);
    foreach (var group in modules)
    {
        // One copy of a declaration common to all TFMs. The header is part of the contract.
        var targets = group.OrderBy(entry => entry.FullName, StringComparer.Ordinal).ToArray();
        var appearances = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        lines.Add("");
        lines.Add($"# {group.Key} [{string.Join(", ", targets.Select(Target))}]");
        foreach (var entry in targets)
        {
            assemblies++;
            using var data = new MemoryStream();
            using (var source = entry.Open()) source.CopyTo(data);
            data.Position = 0;
            using var module = ModuleDefinition.ReadModule(data);
            if (module.Assembly.Name.Name == id)
            {
                foreach (var attribute in module.Assembly.CustomAttributes.Where(a =>
                    a.AttributeType.FullName == "System.Runtime.CompilerServices.InternalsVisibleToAttribute"))
                    grants.Add((id, ((string)attribute.ConstructorArguments[0].Value).Split(',')[0]));
                foreach (var reference in module.AssemblyReferences)
                    references.Add((reference.Name, id));
            }
            foreach (string signature in PublicApi.Read(module).Distinct(StringComparer.Ordinal))
            {
                if (!appearances.TryGetValue(signature, out var list)) appearances[signature] = list = [];
                list.Add(Target(entry));
            }
        }
        foreach (var (signature, present) in appearances)
            lines.Add(present.Count == targets.Length ? signature : $"[{string.Join(", ", present)}] {signature}");
    }

    if (lines.Count == 1) lines.Add("# No lib or ref assemblies.");
    if (writing)
    {
        File.WriteAllText(path, string.Join('\n', lines) + "\n");
        continue;
    }
    if (!missing.Remove(filename))
    {
        Console.Error.WriteLine($"Missing baseline for {id}.");
        failed = true;
        continue;
    }
    string[] expected = File.ReadAllLines(path);
    if (expected.SequenceEqual(lines)) continue;
    failed = true;
    Console.Error.WriteLine($"Public API changed in {id}. Review a fresh snapshot against {path}.");
    foreach (string removed in expected.Except(lines).Take(10)) Console.Error.WriteLine($"- {removed}");
    foreach (string added in lines.Except(expected).Take(10)) Console.Error.WriteLine($"+ {added}");
}
if (packages.Count == 0) throw new InvalidDataException($"No packages in {feed}.");
if (!writing && args.Length != 4 && missing.Count > 0)
{
    failed = true;
    Console.Error.WriteLine("Missing packages: " + string.Join(", ", missing.Order(StringComparer.Ordinal)));
}
string graph = Path.Combine(baseline, "friends.tsv");
var pairs = grants.Intersect(references).Select(pair => pair.Owner + "\t" + pair.Friend).Order(StringComparer.Ordinal).ToArray();
if (writing)
{
    File.WriteAllText(graph, string.Concat(pairs.Select(line => line + "\n")));
}
else
{
    var approved = File.ReadAllLines(graph).Where(line =>
    {
        var ids = line.Split('\t');
        return args.Length != 4 || packages.Contains(ids[0]) && packages.Contains(ids[1]);
    });
    if (!pairs.SequenceEqual(approved))
    {
        failed = true;
        Console.Error.WriteLine("Cross-package internal access changed. Review friends.tsv.");
    }
}
Console.WriteLine($"{(failed ? "FAIL" : writing ? "Snapshot" : "PASS")} API: {packages.Count} packages, {assemblies} assembly targets.");
return failed ? 1 : 0;

static string Target(ZipArchiveEntry entry) => entry.FullName[..entry.FullName.LastIndexOf('/')];
