using WindEngine.Mod;
using WindEngine.Mod.DotNet;
using WindEngine.Mod.JavaScript;
using WindEngine.Mod.Lua;

var rules = new Rules();
var gameplay = typeof(Rules).Assembly;
int points = 10;
Check(rules.Score(ref points, out string? label, 0) == 1010 && points == 1010 && label == "host", "Unhooked call");

using var lua = new ModSession(gameplay);
using var dll = new ModSession(gameplay);
using var js = new ModSession(gameplay);
lua.Reload(new LuaModBackend(), ModPackage.FromText("points.lua", """
    local saved
    hook("score", function(points, label, mode)
        saved = points
        if mode == 3 then
            assert(label.value == "dll")
        end
        points.value = points.value + 100
        label.value = "lua"
        if mode == 3 then return points.value end
        if mode == 6 then error("lua failure") end
        local result = proceed()
        assert(label.value == "host")
        points.value = points.value + 200
        label.value = label.value .. "-lua"
        return result + 200
    end)
    hook("alias", function(first, second)
        assert(first == second and first.value == second.value)
        second.value = second.value + 100
        return proceed()
    end)
    hook("lua-expired", function() return saved.value end)
    """));
string guest = Path.GetFileName(args[0]);
dll.Reload(new DotNetModBackend(), new ModPackage(guest, new Dictionary<string, byte[]>
{
    [guest] = File.ReadAllBytes(args[0])
}));
ResultHookCases.Run();
js.Reload(new JavaScriptModBackend(), ModPackage.FromText("points.js", """
    let saved;
    hook("score", (points, label, mode) => {
        saved = points;
        if (label.value !== null) throw new Error("out input is not default");
        points.value += 1;
        if (mode === 9) return points.value;
        label.value = "js";
        if (mode === 1) return points.value;
        if (mode === 5) throw new Error("js failure");
        if (mode === 8) points.value = 1.5;
        const result = proceed();
        points.value += 2;
        label.value += "-js";
        return result + 2;
    });
    hook("alias", (first, second) => {
        if (first !== second || first.value !== 5) throw new Error("aliased out lost ref input");
        first.value += 1;
        return proceed();
    });
    hook("js-expired", () => saved.value);
    """));

Score(0, 1343, 1343, "host-lua-dll-js", 1);
Score(1, 11, 11, "js", 0);
Score(2, 23, 23, "dll-js", 0);
Score(3, 143, 143, "lua-dll-js", 0);
Failure(4, 1121, "host", "host failure", 1);
Failure(5, 11, "js", "js failure", 0);
Failure(6, 121, "lua", "lua failure", 0);
Failure(7, 21, "dll", "dll failure", 0);
Failure(8, 11, "js", "assign a reference value", 0);
Score(9, 11, 11, null, 0);
Throws(() => Rules.JsExpired(), "reference expired");
Throws(() => Rules.LuaExpired(), "reference expired");

int alias = 5;
Check(Rules.Alias(out alias, ref alias) == 2232 && alias == 1116, "Alias between out and ref across all layers and the original");
long wide = 1L << 55;
Rules.Wide(ref wide);
Check(wide == (1L << 55) + 1, "DLL-only references preserve wide integers");

js.Reload(new JavaScriptModBackend(), ModPackage.FromText("replacement.js", """
    hook("score", (points, label) => {
        points.value *= 3;
        label.value = "reloaded";
        return points.value;
    });
    """));
Score(0, 30, 30, "reloaded", 0);
Console.WriteLine("Hook references passed through the woven gameplay methods, Lua, JavaScript and interpreted DLL callbacks.");

void Score(int mode, int result, int output, string? outputLabel, int originalCalls)
{
    points = 10;
    label = "outside";
    int before = rules.OriginalCalls;
    Check(rules.Score(ref points, out label, mode) == result && points == output && label == outputLabel
        && rules.OriginalCalls == before + originalCalls, $"Score mode {mode} returned points {points}, label '{label}'");
}

void Failure(int mode, int output, string outputLabel, string message, int originalCalls)
{
    points = 10;
    label = "outside";
    int before = rules.OriginalCalls;
    Throws(() => rules.Score(ref points, out label, mode), message);
    Check(points == output && label == outputLabel && rules.OriginalCalls == before + originalCalls,
        $"Failure mode {mode} returned points {points}, label '{label}'");
}

static void Throws(Action action, string expected)
{
    try { action(); }
    catch (Exception error) when (error.ToString().Contains(expected, StringComparison.Ordinal)) { return; }
    throw new InvalidOperationException($"Expected '{expected}'.");
}

static void Check(bool condition, string description)
{
    if (!condition)
    {
        throw new InvalidOperationException(description);
    }
}

internal sealed class Rules
{
    public int OriginalCalls { get; private set; }

    [ModHook("score")]
    public int Score(ref int points, out string? label, int mode)
    {
        try
        {
            points += 1000;
            label = "host";
            if (mode == 4)
            {
                throw new InvalidOperationException("host failure");
            }
            return points;
        }
        finally
        {
            OriginalCalls++;
        }
    }

    [ModHook("alias")]
    public static int Alias(out int first, ref int second)
    {
        first = second + 1000;
        return first + second;
    }

    [ModHook("wide")]
    public static void Wide(ref long points) => points += 2;

    [ModHook("js-expired")]
    public static int JsExpired() => 0;

    [ModHook("lua-expired")]
    public static int LuaExpired() => 0;
}
