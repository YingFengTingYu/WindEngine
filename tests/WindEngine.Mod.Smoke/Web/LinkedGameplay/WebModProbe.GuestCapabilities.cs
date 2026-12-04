using Bootsharp;
using Hello.Mod.Game;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

public static partial class WebModProbe
{
    [Export]
    public static string RunSharpZipCoinGame(string lua, string luaReplacement, string roundJs, string ungrantedJs,
        byte[] guest, byte[] sharpZipLib, byte[] initial, byte[] corrupt, byte[] replacement)
    {
        RequireNativeBrowser();
        using var output = new StringWriter();
        using var errors = new StringWriter();
        var backend = new DotNetModBackend().WithPackageFileSystem().WithConsole(output, errors);
        var rejected = Package(corrupt);
        CoinGameScenario.Run(ModPackage.FromText("bonus.lua", lua), ModPackage.FromText("bonus-v2.lua", luaReplacement),
            ModPackage.FromText("round.js", roundJs), ModPackage.FromText("ungranted.js", ungrantedJs),
            Package(initial), output.WriteLine, PresentCoinGameFrame, Package(replacement), backend, (6, 11),
            rejectedReloads: [("Reject corrupt ZIP", 34, Reject)]);
        if (errors.GetStringBuilder().Length != 0)
        {
            throw new InvalidOperationException(errors.ToString());
        }
        return output.ToString();

        ModPackage Package(byte[] archive) => new("SharpZipRules.dll", new Dictionary<string, byte[]>
        {
            ["SharpZipRules.dll"] = guest,
            ["ICSharpCode.SharpZipLib.dll"] = sharpZipLib,
            ["pickup-rules.zip"] = archive
        });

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

    [Export]
    public static string RunGuestVarargsAndLoadContexts(byte[] guest)
    {
        RequireNativeBrowser();
        return GuestContractsReplay.Run(guest);
    }
}
