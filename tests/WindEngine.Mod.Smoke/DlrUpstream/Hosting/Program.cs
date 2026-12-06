using IronPython.Compiler;
using IronPython.Hosting;
using Microsoft.Scripting;
using Microsoft.Scripting.Hosting;
using Microsoft.Scripting.Utils;

public static class DlrHostingProbe
{
    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(Hosting): Hosting(); break;
            case nameof(RuntimeScope): RuntimeScope(); break;
            case nameof(Objects): Objects(); break;
            case nameof(Classes): Classes(); break;
            case nameof(DelegateConversion): DelegateConversion(); break;
            case nameof(Events): Events(); break;
            case nameof(BooleanMonitorField): BooleanMonitorField(); break;
            default: throw new ArgumentException(args[0]);
        }
    }

    public static void Hosting() => Run(RuntimeScope, Objects, Classes, DelegateConversion, Events);
    public static void RuntimeScope() => Run(RuntimeScope);
    public static void Objects() => Run(Objects);
    public static void Classes() => Run(Classes);
    public static void DelegateConversion() => Run(DelegateConversion);
    public static void Events() => Run(Events);

    public static void BooleanMonitorField()
    {
        var state = new MonitorState { Key = new object() };
        MonitorUtils.Enter(state.Key, ref state.Held);
        Require(ReadBoolean(ref state.Held) && Monitor.IsEntered(state.Key), "acquire through ref bool field");
        MonitorUtils.Exit(state.Key, ref state.Held);
        Require(!ReadBoolean(ref state.Held) && !Monitor.IsEntered(state.Key), "release through ref bool field");
        Console.WriteLine("monitor acquired and released");
    }

    private static bool ReadBoolean(ref bool value) => value;

    private struct MonitorState
    {
        public object Key;
        public bool Held;
    }

    private static void Run(params Action<ScriptEngine>[] phases)
    {
        Console.WriteLine("hosting startup");
        ScriptRuntime runtime = Python.CreateRuntime(new Dictionary<string, object>
        {
            ["CompilationThreshold"] = int.MaxValue,
            ["NoSite"] = true,
            ["Debug"] = true
        });
        var engine = runtime.GetEngine("py");
        Require(ReferenceEquals(runtime, engine.Runtime), "runtime identity");
        foreach (var phase in phases)
            phase(engine);
        runtime.Shutdown();
        Console.WriteLine("hosting shutdown");
    }

    private static void RuntimeScope(ScriptEngine engine)
    {
        Console.WriteLine("runtime scope");
        var runtime = engine.Runtime;
        Require(ReferenceEquals(engine, runtime.GetEngineByFileExtension(".py")), "extension lookup");
        Require(ReferenceEquals(engine, Python.GetEngine(runtime)), "Python language registration");
        Require(ReferenceEquals(engine, runtime.GetEngine("python")) && ReferenceEquals(engine, runtime.GetEngine("ironpython")), "Python aliases");
        ScriptScope first = engine.CreateScope();
        ScriptScope second = engine.CreateScope();
        first.SetVariable("base_score", 30);
        second.SetVariable("base_score", 60);
        first.SetVariable("Base_Score", 80);
        Require(first.ContainsVariable("base_score") && first.GetVariable<int>("Base_Score") == 80, "scope case sensitivity");
        Require(!first.TryGetVariable("unknown", out object _), "missing scope variable");
        Require(first.RemoveVariable("Base_Score") && !first.ContainsVariable("Base_Score"), "remove scope variable");

        const string text = "base_score + 5";
        ScriptSource source = engine.CreateScriptSourceFromString(text, "host-score.py", SourceCodeKind.Expression);
        Require(source.Path == "host-score.py" && source.Kind == SourceCodeKind.Expression && source.GetCode() == text, "named source metadata");
        CompiledCode compiled = source.Compile(Interpreted(engine, first));
        Require(ReferenceEquals(engine, compiled.Engine), "compiled engine");
        int one = compiled.Execute<int>(first);
        int two = compiled.Execute<int>(second);
        first.SetVariable("base_score", 40);
        int again = compiled.Execute<int>(first);
        Require(one == 35 && two == 65 && again == 45, "compiled code scope reuse");
        Console.WriteLine($"scope scores={one},{two},{again}");
    }

    private static void Objects(ScriptEngine engine)
    {
        Console.WriteLine("objects script");
        ScriptScope scope = engine.CreateScope();
        Execute(engine, scope, """
            def add_score(score, bonus):
                return score + bonus

            tickets = {"north": 9}
            original = tickets["north"]
            tickets["north"] = original + 3
            indexed = tickets["north"]
            """);
        int indexed = scope.GetVariable<int>("indexed");
        Require(indexed == 12, "index reads and write");
        Console.WriteLine($"index={indexed}");

        var operations = engine.CreateOperations(scope);
        object fn = scope.GetVariable("add_score");
        Console.WriteLine("objects invoke");
        object result = operations.Invoke(fn, 12, 7);
        int called = (int)result;
        Require(called == 19, "invoke Python function");
        Console.WriteLine($"invoke={called}");

        Console.WriteLine("objects convert");
        double converted = operations.ConvertTo<double>(19);
        object boxedConverted = operations.ConvertTo(19, typeof(double));
        bool trySucceeded = operations.TryConvertTo<int>(19, out int tried);
        bool invalid = operations.TryConvertTo<int>("no points", out _);
        Require(converted == 19 && boxedConverted is double d && d == 19 && trySucceeded && tried == 19 && !invalid, "conversions");
        Console.WriteLine($"convert={converted},{boxedConverted},{tried},{invalid}");
    }

    private static void DelegateConversion(ScriptEngine engine)
    {
        Console.WriteLine("objects delegate");
        ScriptScope scope = engine.CreateScope();
        Execute(engine, scope, """
            def add_score(score, bonus):
                return score + bonus
            """);
        object fn = scope.GetVariable("add_score");
        var callback = engine.CreateOperations(scope).ConvertTo<Func<int, int, int>>(fn);
        int delegated = callback(9, 4);
        Require(delegated == 13, "convert Python function to CLR delegate");
        Console.WriteLine($"delegate={delegated}");
    }

    private static void Classes(ScriptEngine engine)
    {
        Console.WriteLine("classes script");
        ScriptScope scope = engine.CreateScope();
        Execute(engine, scope, """
            class Score:
                def __init__(self, points):
                    self.points = points
                def award(self, rounds):
                    return self.points + rounds

            class BonusScore(Score):
                def award(self, rounds):
                    return self.points + rounds * 2
            """);

        var operations = engine.Operations;
        Console.WriteLine("classes create");
        object regularType = scope.GetVariable("Score");
        object bonusType = scope.GetVariable("BonusScore");
        object regular = operations.CreateInstance(regularType, 10);
        object bonus = operations.CreateInstance(bonusType, 20);
        Console.WriteLine("classes members");
        Require(operations.GetMember<int>(regular, "points") == 10 && operations.GetMember<int>(bonus, "points") == 20, "constructor values");
        operations.SetMember(bonus, "points", 30);
        operations.SetMember(bonus, "temporary", 40);
        Require(operations.ContainsMember(bonus, "temporary") && operations.TryGetMember(bonus, "temporary", out object temp) && (int)temp == 40, "member exists");
        operations.RemoveMember(bonus, "temporary");
        Require(!operations.ContainsMember(bonus, "temporary") && !operations.TryGetMember(bonus, "temporary", out _), "member removed");

        Console.WriteLine("classes dispatch");
        object direct = operations.InvokeMember(regular, "award", 4);
        object overridden = operations.InvokeMember(bonus, "award", 4);
        object bound = operations.GetMember(bonus, "award");
        object boundResult = operations.Invoke(bound, 5);
        scope.SetVariable("bonus", bonus);
        Execute(engine, scope, "owns_base = isinstance(bonus, Score)");
        Require((int)direct == 14 && (int)overridden == 38 && (int)boundResult == 40 && scope.GetVariable<bool>("owns_base"), "inheritance and dispatch");
        Console.WriteLine($"classes scores={direct},{overridden},{boundResult}");
    }

    private static void Events(ScriptEngine engine)
    {
        Console.WriteLine("events subscribe");
        ScriptScope scope = engine.CreateScope();
        var board = new Scoreboard();
        scope.SetVariable("board", board);
        Execute(engine, scope, """
            event_points = 0
            def on_score(points):
                global event_points
                event_points += points
            board.Scored += on_score
            """);
        Console.WriteLine("events raise");
        board.Award(10);
        board.Award(15);
        int observed = scope.GetVariable<int>("event_points");
        Console.WriteLine("events unsubscribe");
        Execute(engine, scope, "board.Scored -= on_score");
        board.Award(99);
        int final = scope.GetVariable<int>("event_points");
        Require(observed == 25 && final == 25, "event subscribe and unsubscribe");
        Console.WriteLine($"events scores={observed},{final}");
    }

    private static PythonCompilerOptions Interpreted(ScriptEngine engine, ScriptScope scope)
    {
        var options = (PythonCompilerOptions)engine.GetCompilerOptions(scope);
        options.Interpreted = true;
        return options;
    }

    private static void Execute(ScriptEngine engine, ScriptScope scope, string text) =>
        engine.CreateScriptSourceFromString(text, "hosting.py", SourceCodeKind.File).Compile(Interpreted(engine, scope)).Execute(scope);

    private static void Require(bool result, string operation)
    {
        if (!result) throw new InvalidOperationException("Unexpected result for " + operation);
    }
}

public sealed class Scoreboard
{
    public event Action<int> Scored;
    public void Award(int points) => Scored?.Invoke(points);
}
