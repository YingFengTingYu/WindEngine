using IronPython.Compiler;
using IronPython.Hosting;
using IronPython.Runtime.Operations;
using Microsoft.Scripting;
using Microsoft.Scripting.Hosting;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

public static partial class IronPythonProbe
{
    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(PythonIntegerType):
                PythonIntegerType();
                break;
            case nameof(PythonBigIntegerType):
                PythonBigIntegerType();
                break;
            case nameof(PythonTypeReflectionFlags):
                PythonTypeReflectionFlags();
                break;
            case nameof(PythonMethodBaseDefinition):
                PythonMethodBaseDefinition();
                break;
            case nameof(PythonStringType):
                PythonStringType();
                break;
            case nameof(PythonTupleType):
                PythonTupleType();
                break;
            case nameof(PythonTypeMemberLookup):
                PythonTypeMemberLookup();
                break;
            case nameof(PythonBuiltinMembers):
                PythonBuiltinMembers();
                break;
            case nameof(PythonTypeMembers):
                PythonTypeMembers();
                break;
            case nameof(Engine):
                Engine();
                break;
            case nameof(Score):
                Score();
                break;
            case nameof(Shop):
                Shop();
                break;
            case nameof(Backpack):
                Backpack();
                break;
            case nameof(GenericOverride):
                GenericOverride();
                break;
            case nameof(EngineWithoutImportLib):
                EngineWithoutImportLib();
                break;
            case nameof(ScoreWithoutImportLib):
                ScoreWithoutImportLib();
                break;
            case nameof(Tokenize):
                Tokenize();
                break;
            case nameof(TokenizeScore):
                TokenizeScore();
                break;
            case nameof(ParseScore):
                ParseScore();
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

    public static void EngineWithoutImportLib()
    {
        CreateEngine(noImportLib: true);
        Console.WriteLine("engine created");
    }

    public static void Score() => RunScore(CreateEngine());

    public static void ScoreWithoutImportLib() => RunScore(CreateEngine(noImportLib: true));

    private static void RunScore(ScriptEngine engine)
    {
        var scope = engine.CreateScope();
        scope.SetVariable("kills", 3);
        scope.SetVariable("combo", 4);
        var source = engine.CreateScriptSourceFromString(ScoreSource);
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
        if (Encoding.Default.GetByteCount("é") != 2 || strictUtf8.GetString([0xC3, 0xA9]) != "é" ||
            strictUtf8.GetPreamble().Length != 0 || ConvertCharacter('λ') != 'λ' || ConvertCharacter((byte)65) != 'A' ||
            AppendCharacters() != "雪λ")
        {
            throw new InvalidOperationException("Unexpected default encoding.");
        }

        var coreAssembly = typeof(void).Assembly;
        var filteredAttributes = coreAssembly.GetCustomAttributes(typeof(ProbeOnlyAttribute), false);
        if (!ReferenceEquals(coreAssembly.Modules.FirstOrDefault(), coreAssembly.ManifestModule) ||
            coreAssembly.GetCustomAttributes<ProbeOnlyAttribute>().Any() ||
            filteredAttributes.Length != 0 || filteredAttributes.GetType() != typeof(ProbeOnlyAttribute[]))
        {
            throw new InvalidOperationException("Unexpected core assembly modules.");
        }

        if (!typeof(IImportMetadata).IsImport || typeof(object).IsImport || typeof(IImportMetadata[]).IsImport)
        {
            throw new InvalidOperationException("Type import metadata changed.");
        }

        if (typeof(System.Runtime.InteropServices.ComTypes.IBindCtx).IsDefined(typeof(CoClassAttribute), false))
        {
            throw new InvalidOperationException("Framework COM metadata changed.");
        }

        if (!typeof(IronPythonProbe).IsVisible || typeof(FixtureItem[]).IsVisible || typeof(List<FixtureItem>).IsVisible ||
            !typeof(List<>).GetGenericArguments()[0].IsVisible)
        {
            throw new InvalidOperationException("Type visibility metadata changed.");
        }

        var framework = typeof(IronPythonProbe).Assembly.GetCustomAttribute<System.Runtime.Versioning.TargetFrameworkAttribute>();
        if (framework?.FrameworkName != ".NETCoreApp,Version=v10.0" || framework.FrameworkDisplayName != ".NET 10.0")
        {
            throw new InvalidOperationException("Target framework metadata changed.");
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

        CheckLazyInitialization();
        var sort = Enumerable.Range(1, 4).Reverse().ToArray();
        Array.Sort(sort, 1, 2);
        if (!sort.SequenceEqual([4, 2, 3, 1]))
        {
            throw new InvalidOperationException("Range or array sorting changed.");
        }

        using var stdout = Console.OpenStandardOutput();
        byte[] prefix = Console.OutputEncoding.GetBytes("console stream: ");
        stdout.Write(prefix, 0, prefix.Length);
        stdout.Flush();
        Console.WriteLine("version, collection copies, encoding, modules, enum array data and event arguments passed");
    }

    private static char ConvertCharacter<T>(T value) where T : IConvertible => value.ToChar(null);

    private static unsafe string AppendCharacters()
    {
        var builder = new StringBuilder();
        fixed (char* pointer = "?雪λ!")
        {
            builder.Append(pointer + 1, 2);
        }

        return builder.ToString();
    }

    private static void CheckLazyInitialization()
    {
        int attempts = 0;
        var fault = new InvalidOperationException("Factory failure.");
        var retry = new Lazy<int>(() => ++attempts == 1 ? throw fault : 75, LazyThreadSafetyMode.PublicationOnly);
        var cache = new Lazy<int>(() => throw fault, isThreadSafe: false);
        if (retry.IsValueCreated || cache.IsValueCreated || !ReferenceEquals(ObserveLazyFailure(retry), fault) ||
            retry.Value != 75 || !retry.IsValueCreated || attempts != 2 ||
            !ReferenceEquals(ObserveLazyFailure(cache), fault) || !ReferenceEquals(ObserveLazyFailure(cache), fault) || cache.IsValueCreated)
        {
            throw new InvalidOperationException("Lazy initialization changed.");
        }
    }

    private static Exception ObserveLazyFailure(Lazy<int> lazy)
    {
        try
        {
            _ = lazy.Value;
        }
        catch (InvalidOperationException fault)
        {
            return fault;
        }

        throw new InvalidOperationException("Expected a lazy initializer exception.");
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

    private static ScriptEngine CreateEngine(bool noImportLib = false, bool debug = false)
    {
        var options = new Dictionary<string, object>
        {
            ["CompilationThreshold"] = int.MaxValue,
            ["NoSite"] = true
        };
        if (noImportLib)
        {
            options["NoImportLib"] = true;
        }

        if (debug)
        {
            options["Debug"] = true;
        }

        return Python.CreateEngine(options);
    }
}
