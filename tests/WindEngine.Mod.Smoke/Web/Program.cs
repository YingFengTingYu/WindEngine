using System.Runtime.CompilerServices;
using System.Text;
#if DELEGATE_REPLAY
using System.Reflection;
#endif
using Bootsharp;
using Hello.Mod;
using Hello.Mod.Game;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;
using WindEngine.Mod.JavaScript;
using WindEngine.Mod.Lua;

public static partial class WebModProbe
{
    private static void Main() { }

    [Export]
    public static string Run(string lua, string js, byte[] guest, byte[] mathNet, byte[] update)
    {
        RequireNativeBrowser();

        var rules = new ScoreRules(3);
        var assembly = typeof(ScoreRules).Assembly;
        var gameApi = ModBindings.FromAssemblies(assembly).Allow("bonus", "round");
        var luaBackend = new LuaModBackend();
        var jsBackend = new JavaScriptModBackend();
        var dllBackend = new DotNetModBackend();
        var bonus = ModPackage.FromText("bonus.lua", lua);
        var doubleScore = ModPackage.FromText("double.js", js);
        var awards = CreateAwardsPackage(guest, mathNet);
        var updatedAwards = new ModPackage("VisualBasicAwards.dll", new Dictionary<string, byte[]>
        {
            ["VisualBasicAwards.dll"] = update
        });
        var results = new StringBuilder();
        ModSession Open() => new(assembly) { GameApi = gameApi };
        void Check(string step, int expected)
        {
            int score = rules.Award(10);
            if (score != expected)
            {
                throw new InvalidOperationException($"{step}: expected {expected}, got {score}.");
            }

            results.AppendLine($"{step} = {score}");
        }

        Check("Original", 11);
        using (var single = Open())
        {
            single.Reload(luaBackend, bonus);
            Check("Lua", 14);
            single.Reload(jsBackend, doubleScore);
            Check("JavaScript", 22);
            single.Reload(dllBackend, awards);
            Check("C# with Math.NET", 17);
        }
        Check("Unload single mod", 11);

        using (var first = Open())
        {
            using (var second = Open())
            {
                using (var third = Open())
                {
                    first.Reload(luaBackend, bonus);
                    second.Reload(jsBackend, doubleScore);
                    third.Reload(dllBackend, awards);
                    Check("Lua + JavaScript + C#", 34);
                    third.Reload(dllBackend, updatedAwards);
                    Check("Reload DLL with VB", 32);
                    first.Reload(luaBackend, ModPackage.FromText("update.lua",
                        "hook('score.award.v1', function() return proceed()+1 end)"));
                    Check("Reload Lua", 28);
                    second.Reload(jsBackend, ModPackage.FromText("update.js",
                        "hook('score.award.v1', () => proceed()*3)"));
                    Check("Reload JavaScript", 40);
                    second.Dispose();
                    Check("Unload JavaScript", 16);
                    third.Dispose();
                    Check("Unload DLL", 12);
                }
            }
        }

        Check("Unload all", 11);
        return results.ToString();
    }

    [Export]
    public static string RunCoinGame(string lua, string luaReplacement, string roundJs, string ungrantedJs,
        byte[] guest, byte[] mathNet)
    {
        RequireNativeBrowser();
        var results = new StringBuilder();
        try
        {
            CoinGameScenario.Run(ModPackage.FromText("bonus.lua", lua), ModPackage.FromText("bonus-v2.lua", luaReplacement),
                ModPackage.FromText("round.js", roundJs), ModPackage.FromText("ungranted.js", ungrantedJs),
                CreateAwardsPackage(guest, mathNet), line => results.AppendLine(line), PresentCoinGameFrame);
        }
        catch (Exception error)
        {
            // Preserve the managed error in the browser report even on NativeAOT.
            return results.AppendLine(error.ToString()).ToString();
        }
        return results.ToString();
    }

    [Import]
    public static partial void PresentCoinGameFrame(string stage, int[] pixels, int width, int height);

#if DELEGATE_REPLAY
    [Export]
    public static string GetDelegatePlayerVersion()
    {
        RequireNativeBrowser();
        return typeof(DotNetModBackend).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? throw new InvalidOperationException("Missing Mod backend build version.");
    }

    [Export]
    public static string RunDelegateCoinGame(string lua, string luaReplacement, string roundJs, string ungrantedJs,
        byte[] guest, byte[] replacement, byte[] mathNet)
    {
        RequireNativeBrowser();
        using var results = new StringWriter();
        using var errors = new StringWriter();
        var backend = new DotNetModBackend().WithConsole(results, errors);
        CoinGameScenario.Run(ModPackage.FromText("bonus.lua", lua), ModPackage.FromText("bonus-v2.lua", luaReplacement),
            ModPackage.FromText("round.js", roundJs), ModPackage.FromText("ungranted.js", ungrantedJs),
            CreateAwardsPackage(guest, mathNet), results.WriteLine, PresentCoinGameFrame,
            CreateAwardsPackage(replacement, mathNet), backend);
        if (errors.GetStringBuilder().Length != 0)
        {
            throw new InvalidOperationException(errors.ToString());
        }
        return results.ToString();
    }

    [Export]
    public static string RunFrameworkMap(byte[] adapter, byte[] guest, string expected) =>
        ReplayFrameworkMap(adapter, guest, expected, null);

    [Export]
    public static string RunFrameworkMapWithGarbageCollection(byte[] adapter, byte[] guest, string expected) =>
        ReplayFrameworkMap(adapter, guest, expected, null, explicitGarbageCollection: true);

    [Export]
    public static string RunFrameworkMapWithDependency(byte[] adapter, byte[] guest, string expected,
        string dependencyName, byte[] dependency) => ReplayFrameworkMap(adapter, guest, expected,
        new Dictionary<string, byte[]> { [dependencyName] = dependency });

    private static string ReplayFrameworkMap(byte[] adapter, byte[] guest, string expected,
        IReadOnlyDictionary<string, byte[]> dependencies, bool explicitGarbageCollection = false)
    {
        RequireNativeBrowser();
        var reference = new List<string>();
        using var input = new StringReader(expected);
        while (input.ReadLine() is { } line)
        {
            reference.Add(line);
        }
        var results = new StringBuilder();
        try
        {
            FrameworkMapReplay.Verify(adapter, guest, reference, line => results.AppendLine(line), dependencies,
                explicitGarbageCollection);
        }
        catch (Exception error)
        {
            results.AppendLine("ERROR framework interface map replay: " + error);
        }
        return results.ToString();
    }
#endif

#if RUNTIME_ASYNC_CONTRACTS
    [Export]
    public static string RunRuntimeAsyncFrameGame(byte[] guest, byte[] symbols)
    {
        RequireNativeBrowser();
        var results = new StringBuilder();
        FrameScenario.Run(guest, symbols, line => results.AppendLine(line), PresentCoinGameFrame);
        return results.ToString();
    }

    [Export]
    public static string RunRuntimeAsyncContracts(string directory)
    {
        RequireNativeBrowser();
        var results = new StringBuilder();
        RuntimeAsyncReplay.Verify(directory, typeof(WebModProbe).Assembly, report: line => results.AppendLine(line));
        return results.ToString();
    }

    [Export]
    public static string RunClrReplay(string directory)
    {
        RequireNativeBrowser();
        var results = new StringBuilder();
        Replay.Verify(directory, line => results.AppendLine(line));
        return results.ToString();
    }
#endif

    private static void RequireNativeBrowser()
    {
        if (RuntimeFeature.IsDynamicCodeSupported || !OperatingSystem.IsBrowser())
        {
            throw new InvalidOperationException("Expected the published browser NativeAOT player.");
        }
    }

    private static ModPackage CreateAwardsPackage(byte[] guest, byte[] mathNet) => new("CSharpAwards.dll",
        new Dictionary<string, byte[]>
        {
            ["CSharpAwards.dll"] = guest,
            ["MathNet.Numerics.dll"] = mathNet
        });

    [Export]
    public static int RunImports(byte[] guest) => ImportProbe.Run(guest);

    [Export]
    public static int RunLibraries(byte[] guest, byte[] rules, byte[] library) => LibraryProfileProbe.Run(guest, rules, library);

#if STANDALONE_CONTRACTS
    [Export]
    public static string RunStandaloneContracts(string manifest, byte[] reflection, byte[] marshal, byte[] stream, byte[] fixture) =>
        StandalonePlayerProbe.Run(manifest, new()
        {
            ["ReflectionMetadataTests.dll"] = reflection, ["StructMarshalTests.dll"] = marshal,
            ["AssemblyStreamTests.dll"] = stream, ["StreamFixture.dll"] = fixture
        });
#endif
#if MONO_CONTRACTS
    [Export]
    public static int RunMonoContracts(string suite, string manifest, byte[] tests, byte[] common) =>
        MonoContractProbe.RunSuite(suite, manifest, tests, common);
#endif
#if CORECLR_CONTRACTS
    [Export]
    public static int RunCoreClrContracts(string suite, string manifest, byte[] tests) =>
        CoreClrContractProbe.RunSuite(suite, manifest, tests);
    [Export]
    public static int RunNkgContracts(string manifest, byte[] tests, byte[] game, byte[] odin, byte[] uniTask,
        byte[] sampler, byte[] hosting, byte[] diagnostics) =>
        CoreClrContractProbe.RunSuite("NkgSmoke", manifest, tests, new Dictionary<string, byte[]>
        {
            ["NKGGameFramework.dll"] = game, ["OdinSerializer.dll"] = odin, ["UniTask.dll"] = uniTask,
            ["NKGGameFramework.Sampler.dll"] = sampler, ["NKGGameFramework.Hosting.dll"] = hosting,
            ["NKGGameFramework.Diagnostics.dll"] = diagnostics
        });
#endif

#if EXTERNAL_CORECLR_CONTRACTS
    [Export]
    public static string GetExternalCoreClrPlayerVersion() =>
        System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(
            typeof(WebModProbe).Assembly)?.InformationalVersion ?? throw new InvalidOperationException("Missing player build version.");

    [Export]
    public static string RunExternalCoreClrContract(byte[] adapter, byte[] guest, byte[] common, string suite,
        string selector, string profile, string adapterSha256, string guestSha256) =>
        ExternalCoreClrProbe.Observe(adapter, guest, common, suite, selector, profile, adapterSha256, guestSha256);
#endif

    [Export]
    public static void RunConformance(byte[] adapter, byte[] tests, byte[] common) => ConformanceProbe.Run(new()
    {
        ["Adapter.dll"] = adapter,
        ["CoreTests.dll"] = tests,
        ["Common.dll"] = common
    });

    [Export]
    public static int[] RunSemantics(byte[] assemblyBytes, int[] caseIds)
    {
        var rules = new ScoreRules(3);
        using var session = new ModSession(typeof(ScoreRules).Assembly);
        const string name = "VmSemantics.dll";
        session.Reload(new DotNetModBackend(), new ModPackage(name,
            new Dictionary<string, byte[]> { [name] = assemblyBytes }));
        return Array.ConvertAll(caseIds, rules.Award);
    }
}
