using System.Globalization;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;

if (args is not [var directory, var framework])
{
    throw new ArgumentException("Pass the replay directory and the guest TFM.");
}

var assembly = typeof(QuestRewards).Assembly;
string source = assembly.Location;
string entry = Path.GetFileName(source);
int major = framework switch
{
    "net10.0" => 10,
    "net11.0" => 11,
    _ => throw new ArgumentException($"Unknown target framework {framework}.")
};
var reference = new Version(major, 0, 0, 0);
string expectedFramework = $".NETCoreApp,Version=v{major}.0";
string name = $"gameplay-{framework}";
string package = Directory.CreateDirectory(Path.Combine(directory, name)).FullName;
string staged = Path.Combine(package, entry);
File.Copy(source, staged, overwrite: true);

using var stream = File.OpenRead(staged);
using var pe = new PEReader(stream);
var metadata = pe.GetMetadataReader();
var runtime = metadata.AssemblyReferences.Select(metadata.GetAssemblyReference)
    .Single(assemblyReference => metadata.GetString(assemblyReference.Name) == "System.Runtime");
var frameworkAttribute = metadata.GetAssemblyDefinition().GetCustomAttributes()
    .Select(metadata.GetCustomAttribute)
    .Single(attribute =>
    {
        if (attribute.Constructor.Kind != HandleKind.MemberReference)
        {
            return false;
        }

        var member = metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor);
        if (member.Parent.Kind != HandleKind.TypeReference)
        {
            return false;
        }

        var type = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        return metadata.GetString(type.Namespace) == typeof(TargetFrameworkAttribute).Namespace
            && metadata.GetString(type.Name) == nameof(TargetFrameworkAttribute);
    });
var attributeValue = metadata.GetBlobReader(frameworkAttribute.Value);
if (attributeValue.ReadUInt16() != 1 || attributeValue.ReadSerializedString() != expectedFramework ||
    runtime.Version != reference || Environment.Version.Major != major)
{
    throw new InvalidOperationException($"Unexpected guest metadata or CoreCLR version for {framework}.");
}

int[] completedQuests = [0, 1, 2, 3, 4];
var results = completedQuests.ToDictionary(count => count, QuestRewards.Award);
string hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(staged)));
Console.Error.WriteLine($"{name}: {RuntimeInformation.FrameworkDescription}, {expectedFramework}, " +
    $"System.Runtime {runtime.Version}, SHA-256 {hash}, " +
    $"results {string.Join(", ", results.Values.Select(value => value.ToString(CultureInfo.InvariantCulture)))}.");
Console.WriteLine(JsonSerializer.Serialize(new
{
    Name = name,
    Entry = entry,
    Files = new[] { entry },
    Hook = "dependency-dispatch",
    Results = results,
    TargetFramework = expectedFramework,
    SystemRuntimeReference = runtime.Version.ToString(),
    CoreClr = RuntimeInformation.FrameworkDescription,
    Sha256 = hash
}));
