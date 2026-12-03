#:property PublishAot=false
#:property TargetFramework=net10.0
#nullable enable
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;

// Test-only desktop entry into the compiled Web probe, before JS marshaling and native publishing.
var assemblyPath = Path.GetFullPath(args[0]);
var dependencies = Path.GetDirectoryName(assemblyPath)!;
var defaultReplay = Path.GetFullPath(args[1]);
var planned = Path.GetFullPath(args[2]);
var target = Path.GetFullPath(args[3]);
AssemblyLoadContext.Default.Resolving += (context, name) =>
{
    var file = Path.Combine(dependencies, name.Name + ".dll");
    return File.Exists(file) ? context.LoadFromAssemblyPath(file) : null;
};
var web = AssemblyLoadContext.Default.LoadFromAssemblyPath(assemblyPath).GetType("WebModProbe", true)!;
var version = (string)web.GetMethod("GetExternalCoreClrPlayerVersion")!.Invoke(null, null)!;
var probe = web.GetMethod("RunExternalCoreClrContract")!;
var legacy = web.GetMethod("RunConformance")!;
using var report = File.CreateText(target);
var expected = new Dictionary<string, string>();
foreach (var line in File.ReadLines(Path.Combine(defaultReplay, "cases.jsonl")))
{
    using var parsed = JsonDocument.Parse(line);
    expected.Add(parsed.RootElement.GetProperty("name").GetString()!, parsed.RootElement.GetProperty("status").GetString()!);
}
int defaults = 0, configuredPass = 0;
foreach (string group in new[] { "Smoke", "GcContracts", "ApiContracts", "ApiVarargs" })
{
    var directory = Path.Combine(defaultReplay, group);
    var guest = File.ReadAllBytes(Path.Combine(directory, "CoreTests.dll"));
    var common = File.ReadAllBytes(Path.Combine(directory, "Common.dll"));
    using var adapters = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "adapters.json")));
    foreach (var item in adapters.RootElement.EnumerateObject())
    {
        var adapter = item.Value.GetBytesFromBase64();
        string? error = null;
        try { legacy.Invoke(null, [adapter, guest, common]); }
        catch (TargetInvocationException e) { var root = e.GetBaseException(); error = root.GetType().FullName + ": " + root.Message; }
        if ((error == null) != (expected[item.Name] == "passed"))
            throw new InvalidDataException($"Default Web entry: {item.Name}: {error}");
    }
    foreach (string profile in new[] { "default", "upstream-contracts" })
    {
        if (group == "ApiVarargs" && profile != "default") continue;
        var folder = profile == "default" ? "trusted-default" : "configured";
        using var plan = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(planned, folder, group, "adapters.json")));
        foreach (var item in plan.RootElement.EnumerateObject())
        {
            var detail = item.Value;
            var adapter = detail.GetProperty("adapter").GetBytesFromBase64();
            string hash = detail.GetProperty("adapterSha256").GetString()!, guestHash = detail.GetProperty("guestSha256").GetString()!;
            string? setting = detail.GetProperty("setting").GetString(), suite = detail.GetProperty("suite").GetString();
            string? result = (string?)probe.Invoke(null, [adapter, guest, common, suite, item.Name, profile, hash, guestHash]);
            var expectedDefault = profile == "default" && expected[item.Name] == "browser-failed";
            var marker = "expected-default:" + setting + "\n";
            if (expectedDefault ? result == null || !result.StartsWith(marker, StringComparison.Ordinal) || result.Length == marker.Length : result != "passed")
                throw new InvalidDataException($"Unexpected managed Web return for {profile} {item.Name}: {result}");
            report.WriteLine(JsonSerializer.Serialize(new { host = "desktop-managed-Web", version, name = item.Name, profile,
                setting = profile == "default" ? null : setting, adapterSha256 = hash, sha256 = guestHash, result }));
            if (profile == "default") defaults++;
            else configuredPass++;
        }
    }
}
if (defaults != 98 || configuredPass != 18) throw new InvalidDataException("Incomplete managed transport verification.");
Console.WriteLine($"Desktop managed Web probe {version}, {RuntimeInformation.FrameworkDescription}: 98 default status matches, 18 configured returns. Compiled Web.dll SHA-256 {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(assemblyPath)))}.");
