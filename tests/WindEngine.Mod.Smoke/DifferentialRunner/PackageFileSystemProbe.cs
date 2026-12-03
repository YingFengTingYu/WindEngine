using System.Text;
using Hello.Mod;
using Mono.Cecil;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

internal static class PackageFileSystemProbe
{
    internal static void Run(string guestPath)
    {
        using var metadata = AssemblyDefinition.ReadAssembly(guestPath);
        var module = metadata.MainModule;
        foreach (var method in module.GetTypes().SelectMany(type => type.Methods))
        {
            foreach (var attr in method.CustomAttributes.Where(a =>
                        a.AttributeType.FullName == typeof(ModCallbackAttribute).FullName ||
                        a.AttributeType.FullName == typeof(ModEntryAttribute).FullName).ToArray())
            {
                method.CustomAttributes.Remove(attr);
            }
        }

        var exposed = module.GetType("VmSemantics.PackageFileSystemCases").Methods.Single(m => m.Name == "Evaluate");
        var marker = new CustomAttribute(module.ImportReference(typeof(ModCallbackAttribute).GetConstructor([typeof(string)])!));
        marker.ConstructorArguments.Add(new(module.TypeSystem.String, "score.award.v1"));
        exposed.CustomAttributes.Add(marker);
        using var image = new MemoryStream();
        metadata.Write(image);
        var package = new ModPackage("VmSemantics.dll", new Dictionary<string, byte[]>
        {
            ["VmSemantics.dll"] = image.ToArray(),
            ["assets/message.txt"] = [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("冬青")]
        });
        var game = new ScoreRules(0);
        using var first = new ModSession(typeof(ScoreRules).Assembly);
        var restricted = new DotNetModBackend();
        Reject(() => first.Reload(restricted, package), "unavailable framework call");
        var enabled = restricted.WithPackageFileSystem();
        first.Reload(enabled, package);
        Check(0, 1);
        Check(1, 1);
        Check(2, 1);
        using (var second = new ModSession(typeof(ScoreRules).Assembly))
        {
            second.Reload(enabled, package);
            Check(2, 0);
            Check(10, 1);
            Check(8, 1);
        }
        Check(2, 1);
        Reject(() => game.Award(3), nameof(UnauthorizedAccessException));
        Reject(() => game.Award(4), nameof(UnauthorizedAccessException));
        Reject(() => game.Award(5), nameof(UnauthorizedAccessException));
        Reject(() => game.Award(6), nameof(UnauthorizedAccessException));
        Check(7, 1);
        Check(9, 1);
        Reject(() => game.Award(11), nameof(ArgumentException));
        first.Reload(enabled, package);
        Check(2, 0);
        Check(0, 1);
        Console.WriteLine("  virtual package files: UTF-8, independent sessions, read-only resources and path boundaries checked");

        void Check(int step, int expected)
        {
            int actual = game.Award(step);
            if (actual != expected)
            {
                throw new InvalidOperationException($"Virtual file system case {step}: expected {expected}, got {actual}.");
            }
        }
        static void Reject(Action action, string diagnostic)
        {
            try { action(); }
            catch (Exception error) when (error.ToString().Contains(diagnostic, StringComparison.Ordinal)) { return; }
            throw new InvalidOperationException($"Expected file access rejection: {diagnostic}.");
        }
    }
}
