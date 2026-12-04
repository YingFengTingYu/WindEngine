using System.Text;
using Hello.Mod;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

namespace Hello.Mod.Game;

internal static class SharpZipRulesReplay
{
    private const string Library = "ICSharpCode.SharpZipLib.dll";
    private const string Rules = "pickup-rules.zip";

    internal static void Run(string directory)
    {
        var output = Console.Out;
        Encoding.RegisterProvider(new HostDefaultEncodingProbe());
        var scripts = new ModFiles(Path.Combine(AppContext.BaseDirectory, "mods"));
        var backend = new DotNetModBackend().WithPackageFileSystem();
        var rejected = ReadPackage("rejected");
        CoinGameScenario.Run(scripts.Text("bonus.lua"), scripts.Text("bonus-v2.lua"), scripts.Text("round.js"),
            scripts.Text("ungranted.js"), ReadPackage("initial"), output.WriteLine,
            csharpReplacement: ReadPackage("replacement"), csharpBackend: backend, csharpBonuses: (6, 11),
            rejectedReloads: [("Reject corrupt ZIP", 34, Reject)]);

        ModPackage ReadPackage(string variant) =>
            new ModFiles(Path.Combine(directory, variant)).Assembly("SharpZipRules", Rules, Library);

        void Reject(ModSession session)
        {
            try
            {
                session.Reload(backend, rejected);
            }
            catch (FormatException error) when (error.Message == "The pickup rule archive failed ZIP validation.")
            {
                return;
            }
            throw new InvalidOperationException("The game accepted a mod package with a damaged pickup rule archive.");
        }
    }

    private sealed class HostDefaultEncodingProbe : EncodingProvider
    {
        public override Encoding? GetEncoding(string name) => null;

        public override Encoding? GetEncoding(int codepage) => codepage == 0
            ? throw new InvalidOperationException("The mod consulted the host's default encoding provider.")
            : null;
    }
}
