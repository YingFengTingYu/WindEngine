using IronPython.Compiler;
using IronPython.Hosting;
using IronPython.Runtime.Operations;
using Microsoft.Scripting;
using Microsoft.Scripting.Hosting;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

public static class IronPythonProbe
{
    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(Engine):
                Engine();
                break;
            case nameof(Score):
                Score();
                break;
            case nameof(Tokenize):
                Tokenize();
                break;
            case nameof(IntegerOperations):
                IntegerOperations();
                break;
            case nameof(Prerequisites):
                Prerequisites();
                break;
            default:
                throw new ArgumentException("Unknown IronPython probe case.");
        }
    }

    public static void Engine()
    {
        CreateEngine();
        Console.WriteLine("engine created");
    }

    public static void Score()
    {
        var engine = CreateEngine();
        var scope = engine.CreateScope();
        scope.SetVariable("kills", 3);
        scope.SetVariable("combo", 4);
        var source = engine.CreateScriptSourceFromString("""
            def award(kills, combo):
                score = 0
                for streak in range(1, kills + 1):
                    score += 10 * streak
                return score + max(0, combo - 1) * 5

            score = award(kills, combo)
            """);
        var options = (PythonCompilerOptions)engine.GetCompilerOptions(scope);
        options.Interpreted = true;
        source.Compile(options).Execute(scope);
        var score = scope.GetVariable<int>("score");
        if (score != 75)
        {
            throw new InvalidOperationException("Unexpected Python score.");
        }

        Console.WriteLine(score);
    }

    public static void Tokenize()
    {
        var tokenizer = new Tokenizer();
        using var reader = new StringReader("score = 60 + 15");
        tokenizer.Initialize(null, reader, null, SourceLocation.MinValue);
        for (int i = 0; i < 5; i++)
        {
            Console.WriteLine(tokenizer.GetNextToken().Image);
        }
    }

    public static void IntegerOperations()
    {
        Console.WriteLine((int)Int32Ops.Add(60, 15));
        Console.WriteLine(Int32Ops.Mod(-1, 8));
    }

    public static void Prerequisites()
    {
        object versionValue = new AssemblyName("Fixture, Version=3.4.2.0").Version;
        var version = (Version)versionValue;
        if (versionValue.GetType() != typeof(Version) || versionValue.ToString() != "3.4.2.0" ||
            version.Major != 3 || version.Minor != 4 || version.Build != 2 || version.Revision != 0 ||
            version.ToString(2) != "3.4" || new Version(3, 4).ToString() != "3.4")
        {
            throw new InvalidOperationException("Version components changed.");
        }

        var elements = new[] { new FixtureItem(60), new FixtureItem(15) };
        CheckCopy(elements);
        CheckCopy(new List<FixtureItem>(elements));
        Encoding strictUtf8 = new UTF8Encoding(false, true);
        if (Encoding.Default.GetByteCount("é") != 2 || strictUtf8.GetString([0xC3, 0xA9]) != "é")
        {
            throw new InvalidOperationException("Unexpected default encoding.");
        }

        var coreAssembly = typeof(void).Assembly;
        if (!ReferenceEquals(coreAssembly.Modules.FirstOrDefault(), coreAssembly.ManifestModule) ||
            coreAssembly.GetCustomAttributes<ProbeOnlyAttribute>().Any())
        {
            throw new InvalidOperationException("Unexpected core assembly modules.");
        }

        if (!typeof(IImportMetadata).IsImport || typeof(object).IsImport || typeof(IImportMetadata[]).IsImport)
        {
            throw new InvalidOperationException("Type import metadata changed.");
        }

        PlatformID[] platforms = [PlatformID.Win32NT, PlatformID.Unix, PlatformID.MacOSX];
        if (platforms[0] != PlatformID.Win32NT || platforms[1] != PlatformID.Unix || platforms[2] != PlatformID.MacOSX)
        {
            throw new InvalidOperationException("Framework enum array data changed.");
        }
        CheckPlatforms(platforms);
        CheckPlatforms(new List<PlatformID>(platforms));

        EventArgs eventArgs = new ScoreEventArgs(75);
        if (((ScoreEventArgs)eventArgs).Score != 75)
        {
            throw new InvalidOperationException("Event arguments changed.");
        }

        Console.WriteLine("version, collection copies, encoding, modules, enum array data and event arguments passed");
    }

    private static void CheckCopy(ICollection<FixtureItem> source)
    {
        var items = new FixtureItem[3];
        source.CopyTo(items, 1);
        if (items[0] != null || items[1].Score != 60 || items[2].Score != 15)
        {
            throw new InvalidOperationException("Collection copy changed.");
        }
    }

    private static void CheckPlatforms(ICollection<PlatformID> source)
    {
        var platforms = new PlatformID[3];
        source.CopyTo(platforms, 0);
        if (platforms[0] != PlatformID.Win32NT || platforms[1] != PlatformID.Unix || platforms[2] != PlatformID.MacOSX)
        {
            throw new InvalidOperationException("Framework enum array copy changed.");
        }
    }

    private sealed class FixtureItem(int score)
    {
        public int Score { get; } = score;
    }

    private sealed class ScoreEventArgs(int score) : EventArgs
    {
        public int Score { get; } = score;
    }

    private sealed class ProbeOnlyAttribute : Attribute;

    [ComImport]
    [Guid("D9AA6577-B912-411B-BCFB-F2D86159C086")]
    private interface IImportMetadata;

    private static ScriptEngine CreateEngine() => Python.CreateEngine(new Dictionary<string, object>
    {
        ["CompilationThreshold"] = int.MaxValue,
        ["NoSite"] = true
    });
}
