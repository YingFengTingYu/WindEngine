using IronPython.Compiler;
using Microsoft.Scripting;

public static partial class IronPythonProbe
{
    public static void Backpack()
    {
        ShopPhase("startup");
        var engine = CreateEngine(debug: true);
        var scope = engine.CreateScope();
        ShopPhase("compile");
        using var resource = typeof(IronPythonProbe).Assembly.GetManifestResourceStream("backpack.py");
        using var source = new StreamReader(resource);
        var options = (PythonCompilerOptions)engine.GetCompilerOptions(scope);
        options.Interpreted = true;
        var module = engine.CreateScriptSourceFromString(source.ReadToEnd(), "backpack.py", SourceCodeKind.File).Compile(options);
        var tick = engine.CreateScriptSourceFromString("""
            balance = run_turn(turn)
            torches = backpack.items["torch"]
            declined = backpack.declined
            """).Compile(options);

        ShopPhase("module");
        module.Execute(scope);
        ShopPhase("first");
        RunShopTurn(scope, tick, 0, 23, 3, 1);
        ShopPhase("repeat");
        RunShopTurn(scope, tick, 1, 2, 4, 2);
    }
}
