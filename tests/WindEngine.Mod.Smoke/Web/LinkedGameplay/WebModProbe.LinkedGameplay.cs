using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Bootsharp;
using Hello.Mod.Game;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

public static partial class WebModProbe
{
    [Export]
    public static string GetLinkedGamePlayerInfo()
    {
        RequireNativeBrowser();
        var version = typeof(DotNetModBackend).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return $"{RuntimeInformation.ProcessArchitecture} {RuntimeFeature.IsDynamicCodeSupported} {version}";
    }

    [Export]
    public static string RunLinkedCoinGame(string lua, string luaReplacement, string roundJs, string ungrantedJs,
        byte[] initial, byte[] initialModule, byte[] replacement, byte[] replacementModule, int initialBonus, int replacementBonus) =>
        PlayCoins(lua, luaReplacement, roundJs, ungrantedJs, (initial, initialModule, initialBonus),
            (replacement, replacementModule, replacementBonus), null);

    [Export]
    public static string RunLinkedCoinRecovery(string lua, string luaReplacement, string roundJs, string ungrantedJs,
        byte[] initial, byte[] initialModule, byte[] replacement, byte[] replacementModule, int initialBonus,
        int replacementBonus, byte[] rejectedManifest) =>
        PlayCoins(lua, luaReplacement, roundJs, ungrantedJs, (initial, initialModule, initialBonus),
            (replacement, replacementModule, replacementBonus), rejectedManifest);

    [Export]
    public static string RunLinkedCoinScriptRecovery(string lua, string luaReplacement, string roundJs, string ungrantedJs,
        byte[] initial, byte[] initialModule, byte[] replacement, byte[] replacementModule, int initialBonus,
        int replacementBonus, byte[] rejectedManifest, string javascriptReplacement) =>
        PlayCoins(lua, luaReplacement, roundJs, ungrantedJs, (initial, initialModule, initialBonus),
            (replacement, replacementModule, replacementBonus), rejectedManifest, ModPackage.FromText("round-v2.js", javascriptReplacement));

    private static string PlayCoins(string lua, string luaReplacement, string roundJs, string ungrantedJs,
        (byte[], byte[], int) initial, (byte[], byte[], int) replacement, byte[]? rejectedManifest,
        ModPackage? javascriptReplacement = null)
    {
        RequireNativeBrowser();
        using var results = new StringWriter();
        using var errors = new StringWriter();
        var backend = new DotNetModBackend().WithExplicitGarbageCollection().WithConsole(results, errors);
        LinkedCoinReplay.Run(ModPackage.FromText("bonus.lua", lua), ModPackage.FromText("bonus-v2.lua", luaReplacement),
            ModPackage.FromText("round.js", roundJs), ModPackage.FromText("ungranted.js", ungrantedJs),
            initial, replacement, rejectedManifest, backend, results.WriteLine, PresentCoinGameFrame, javascriptReplacement);
        if (errors.GetStringBuilder().Length != 0)
        {
            throw new InvalidOperationException(errors.ToString());
        }
        return results.ToString();
    }

    [Export]
    public static string GetNativeTupleLayout()
    {
        RequireNativeBrowser();
        using var results = new StringWriter();
        TupleLayout.Measure(results);
        return results.ToString();
    }

    [Export]
    public static string GetNativeWideTupleLayout()
    {
        RequireNativeBrowser();
        using var results = new StringWriter();
        WideTupleLayout.Measure(results);
        return results.ToString();
    }

    [Export]
    public static string GetInterpretedTupleLayout(byte[] adapter, byte[] guest)
    {
        RequireNativeBrowser();
        using var results = new StringWriter();
        using var errors = new StringWriter();
        ConformanceProbe.Run(new() { ["Adapter.dll"] = adapter, ["TupleLayout.dll"] = guest },
            new DotNetModBackend().WithConsole(results, errors));
        if (errors.GetStringBuilder().Length != 0)
        {
            throw new InvalidOperationException(errors.ToString());
        }
        return results.ToString();
    }

    [Export]
    public static string RunLinkedContract(byte[] adapter, string expected, string packagePaths, int[] lengths, byte[] payload,
        bool explicitGarbageCollection)
    {
        RequireNativeBrowser();
        return ReplayLinkedContract(adapter, expected, packagePaths, lengths, payload, explicitGarbageCollection);
    }

    [Export]
    public static string RunFrameworkIlContract(byte[] adapter, string expected, string packagePaths, int[] lengths, byte[] payload,
        byte[] gameLibrary)
    {
        RequireNativeBrowser();
        ArgumentNullException.ThrowIfNull(gameLibrary);
        return ReplayLinkedContract(adapter, expected, packagePaths, lengths, payload, false, gameLibrary);
    }

    private static string ReplayLinkedContract(byte[] adapter, string expected, string packagePaths, int[] lengths, byte[] payload,
        bool explicitGarbageCollection, byte[]? gameLibrary = null)
    {
        string[] paths = packagePaths.Split('\n');
        if (paths.Length != lengths.Length)
        {
            throw new InvalidDataException("Each package path needs one file length.");
        }

        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["Adapter.dll"] = adapter };
        int offset = 0;
        for (int i = 0; i < lengths.Length; i++)
        {
            int length = lengths[i];
            if ((uint)length > (uint)(payload.Length - offset))
            {
                throw new InvalidDataException("A package file exceeds the payload.");
            }
            files.Add(paths[i], payload.AsSpan(offset, length).ToArray());
            offset += length;
        }
        if (offset != payload.Length)
        {
            throw new InvalidDataException("The payload contains trailing bytes.");
        }

        using var output = new StringWriter();
        using var errors = new StringWriter();
        var backend = (gameLibrary == null ? new DotNetModBackend() : ConformanceProbe.CreateFrameworkIlBackend())
            .WithConsole(output, errors);
        if (explicitGarbageCollection) backend = backend.WithExplicitGarbageCollection();
        if (gameLibrary == null)
        {
            ConformanceProbe.Run(files, backend);
        }
        else
        {
            ConformanceProbe.RunFrameworkIl(files, backend, gameLibrary);
        }
        string observed = output.ToString().ReplaceLineEndings("\n");
        if (observed.Length == 0 || observed != expected.ReplaceLineEndings("\n") || errors.GetStringBuilder().Length != 0)
        {
            throw new InvalidOperationException($"CLR stdout: {expected}\nPlayer stdout: {observed}\nPlayer stderr: {errors}");
        }
        return observed;
    }
}
