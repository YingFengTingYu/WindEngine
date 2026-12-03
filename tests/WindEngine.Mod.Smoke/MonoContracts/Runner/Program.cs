using Mono.Cecil;
using MonoContractGuest;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;
using System.Globalization;

[assembly: ModHookExport("contract", "System.Int32", ["System.Int32"])]

var host = typeof(Program).Assembly;
var original = File.ReadAllBytes(typeof(Guest).Assembly.Location);
var backend = new DotNetModBackend();
if (args is ["--invariant-clr"])
{
    if (GlobalizationCases.Invariant() != 3)
    {
        throw new Exception("Invariant CLR oracle failed.");
    }

    Console.WriteLine("Invariant CLR oracle passed.");
    return;
}
Run(original, backend, 0, 0);
Run(original, backend.WithMonoCompatibility(), 2, 4);
var previous = CultureInfo.CurrentCulture;
var previousUi = CultureInfo.CurrentUICulture;
try
{
    CultureInfo turkish = null;
    try { turkish = CultureInfo.GetCultureInfo("tr-TR"); }
    catch (CultureNotFoundException) { }
    if (turkish != null)
    {
        CultureInfo.CurrentCulture = turkish;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr-FR");
        Run(original, backend, 4, GlobalizationCases.HostCulture());
    }
    Run(original, backend.WithInvariantGlobalization(), 3, 3);
    if (turkish != null)
    {
        Run(original, backend.WithMonoCompatibility(), 4, 4);
    }

    Run(original, backend.WithInvariantGlobalization().WithMonoCompatibility(), 3, 3);
    if (turkish != null)
    {
        Run(original, backend, 4, GlobalizationCases.HostCulture());
    }
}
finally
{
    CultureInfo.CurrentCulture = previous;
    CultureInfo.CurrentUICulture = previousUi;
}

// Change only the core library reference, leaving the guest method bodies identical.
using var guest = AssemblyDefinition.ReadAssembly(new MemoryStream(original));
var core = guest.MainModule.AssemblyReferences.Single(r => r.Name == "System.Runtime");
core.Name = "mscorlib";
core.Version = new Version(4, 0, 0, 0);
core.PublicKeyToken = Convert.FromHexString("B77A5C561934E089");
using var image = new MemoryStream();
guest.Write(image);
Run(image.ToArray(), backend, 1, 1);
Console.WriteLine("Modern and Mono metadata, four legacy number formats, and invariant globalization session isolation passed.");

void Run(byte[] bytes, DotNetModBackend profile, int input, int expected)
{
    using var session = new ModSession(host);
    const string name = "MonoContractGuest.dll";
    session.Reload(profile, new ModPackage(name, new Dictionary<string, byte[]> { [name] = bytes }));
    if (!ModDispatch.TryInvoke(host.GetName().Name + ":contract", null, [input], (_, _) => null, out var result) ||
        !Equals(result, expected))
    {
        throw new Exception($"Contract {input} returned {result}, expected {expected}.");
    }
}
