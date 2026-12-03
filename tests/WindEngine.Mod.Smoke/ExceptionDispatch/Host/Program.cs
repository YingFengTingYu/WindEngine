using System.Text.RegularExpressions;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("wave.update", "System.Void", [])]
[assembly: ModHookExport("wave.budget", "System.Int32", ["System.Boolean"])]

if (args is not [var callbackImage, var rulesImage])
{
    throw new ArgumentException("Expected the callback and rules fixture DLL paths.");
}

var hostAssembly = typeof(Program).Assembly;
string hook = hostAssembly.GetName().Name + ":wave.update";
string entry = Path.GetFileName(callbackImage);
var files = new Dictionary<string, byte[]>
{
    [entry] = File.ReadAllBytes(callbackImage),
    [Path.GetFileName(rulesImage)] = File.ReadAllBytes(rulesImage)
};

string withoutSymbols = Observe(false);
foreach (string image in args)
{
    string pdb = Path.ChangeExtension(image, ".pdb");
    files.Add(Path.GetFileName(pdb), File.ReadAllBytes(pdb));
}
string withSymbols = Observe(true);
Require(Regex.Replace(withSymbols, @" in [^\r\n]+:line [0-9]+", "") == withoutSymbols,
    "Portable PDBs changed the guest methods or IL offsets.");

var ordinary = Capture(() => throw new InvalidOperationException("host exception", new Exception("host cause")));
Require(DotNetModBackend.GetGuestStackTrace(ordinary) is null, "Found a guest trace on a host exception.");

string budgetTrace = ObserveBudget();
Console.WriteLine("Without portable PDBs:\n" + withoutSymbols);
Console.WriteLine("With portable PDBs:\n" + withSymbols);
Console.WriteLine("Instruction budget exceeded:\n" + budgetTrace);

string Observe(bool withSymbols)
{
    string trace;
    Exception pending;
    using (var session = new ModSession(hostAssembly))
    {
        session.Reload(new DotNetModBackend(), new ModPackage(entry, files));
        var failure = Capture(InvokeHook);
        Require(failure is InvalidOperationException && failure.InnerException is not null &&
            failure.Message.Contains(hook, StringComparison.Ordinal), "Expected the gameplay hook failure wrapper.");

        Exception original = failure.GetBaseException();
        Require(original.GetType() == typeof(InvalidOperationException) && original.Message == "wave failed",
            "The guest exception type or message changed.");

        trace = DotNetModBackend.GetGuestStackTrace(failure) ?? throw new InvalidOperationException("Missing guest trace.");
        var wrapped = new ApplicationException("gameplay failed", new Exception("update failed", failure));
        Require(DotNetModBackend.GetGuestStackTrace(wrapped) == trace, "Nested game exceptions hid the guest trace.");

        pending = Capture(InvokeHook);
    }

    Require(!ModDispatch.HasHook(hook), "The gameplay callback remained active after disposal.");
    Require(DotNetModBackend.GetGuestStackTrace(pending) == trace, "Unloading the mod changed its guest trace.");

    Match rulesFrame = Regex.Match(trace, @"TraceCases\.Escape \(IL_[0-9A-F]{4,}\)[^\r\n]*");
    Match callbackFrame = Regex.Match(trace, @"WaveCallback\.Update \(IL_[0-9A-F]{4,}\)[^\r\n]*");
    Require(rulesFrame.Success && callbackFrame.Success && rulesFrame.Index < callbackFrame.Index,
        "Expected the throwing method and callback with IL offsets.\n" + trace);
    if (withSymbols)
    {
        Require(Regex.IsMatch(rulesFrame.Value, @"\bWaveRules\.cs:line 405$") &&
            Regex.IsMatch(callbackFrame.Value, @"\bWaveCallback\.cs:line 210$"),
            "Expected the package source positions for both guest methods.\n" + trace);
    }
    else
    {
        Require(!trace.Contains(":line ", StringComparison.Ordinal), "Found source positions without packaged PDBs.\n" + trace);
    }
    return trace;
}

string ObserveBudget()
{
    const int instructionLimit = 64;
    string budgetHook = hostAssembly.GetName().Name + ":wave.budget";
    var limits = new DotNetModLimits(instructionLimit, TimeSpan.FromSeconds(5));
    using var session = new ModSession(hostAssembly);
    session.Reload(new DotNetModBackend(limits), new ModPackage(entry, files));

    var failure = Capture(() => ModDispatch.TryInvoke(budgetHook, null, [true], (_, _) => -2, out _));
    Require(failure is InvalidOperationException && failure.InnerException is not null &&
        failure.Message.Contains(budgetHook, StringComparison.Ordinal), "Expected the budget hook failure wrapper.");
    Exception original = failure.GetBaseException();
    Require(original.GetType().Name == "VmLimitException" &&
        original.Message.EndsWith($"exceeded its execution budget of {instructionLimit} instructions.", StringComparison.Ordinal),
        "The instruction budget error was replaced.");

    string trace = DotNetModBackend.GetGuestStackTrace(failure) ?? throw new InvalidOperationException("Missing budget exhaustion trace.");
    Require(Regex.IsMatch(trace, @"TraceCases\.SpendBudget \(IL_[0-9A-F]{4,}\) in [^\r\n]*\bBudgetRules\.cs:line 512\r?$", RegexOptions.Multiline) &&
        Regex.IsMatch(trace, @"WaveCallback\.Budget \(IL_[0-9A-F]{4,}\)"),
        "Expected the method that exhausted the budget and its callback with IL offsets.\n" + trace);

    Require(ModDispatch.TryInvoke(budgetHook, null, [false], (_, _) => -2, out object? result) && result is 42,
        "The same callback could not complete after the instruction budget was exceeded.");
    return trace;
}

void InvokeHook() => ModDispatch.TryInvoke(hook, null, [], (_, _) => null, out _);

static Exception Capture(Action call)
{
    try { call(); }
    catch (Exception error) { return error; }
    throw new InvalidOperationException("The expected exception did not escape.");
}

static void Require(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}
