using IronPython.Compiler;
using Microsoft.Scripting.Hosting;

public static partial class IronPythonProbe
{
    public static void Shop()
    {
        ShopPhase("startup");
        var engine = CreateEngine();
        var scope = engine.CreateScope();
        ShopPhase("compile");
        using var resource = typeof(IronPythonProbe).Assembly.GetManifestResourceStream("shop.py");
        using var source = new StreamReader(resource);
        var options = (PythonCompilerOptions)engine.GetCompilerOptions(scope);
        options.Interpreted = true;
        var module = engine.CreateScriptSourceFromString(source.ReadToEnd()).Compile(options);
        var tick = engine.CreateScriptSourceFromString("""
            balance = run_turn(turn)
            torches = backpack["items"]["torch"]
            declined = backpack["declined"]
            """).Compile(options);

        ShopPhase("module");
        module.Execute(scope);
        ShopPhase("first");
        RunShopTurn(scope, tick, 0, 23, 3, 1);
        ShopPhase("repeat");
        RunShopTurn(scope, tick, 1, 2, 4, 2);
    }

    private static void RunShopTurn(ScriptScope scope, CompiledCode tick, int turn, int coins, int torches, int declined)
    {
        scope.SetVariable("turn", turn);
        tick.Execute(scope);
        int balance = scope.GetVariable<int>("balance");
        int count = scope.GetVariable<int>("torches");
        int rejected = scope.GetVariable<int>("declined");
        Console.WriteLine($"turn={turn} coins={balance} torches={count} declined={rejected}");
        if (balance != coins || count != torches || rejected != declined)
            throw new InvalidOperationException("Unexpected shop state.");
    }

    private static void ShopPhase(string name) => Console.WriteLine(name);
}
