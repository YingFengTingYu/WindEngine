using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("leanclr.case", "System.Void", new string[0])]

if (args is not [var guest, var adapter])
{
    throw new ArgumentException("Expected the guest assembly and callback adapter paths.");
}

var host = typeof(Program).Assembly;
var package = new ModPackage("Adapter.dll", new Dictionary<string, byte[]>
{
    [Path.GetFileName(guest)] = File.ReadAllBytes(guest),
    ["Adapter.dll"] = File.ReadAllBytes(adapter)
});
var backend = new DotNetModBackend().WithConsole(Console.Out, Console.Error);
string hook = host.GetName().Name + ":leanclr.case";
using var first = new ModSession(host);
first.Reload(backend, package);
Invoke();
Invoke();

using (var second = new ModSession(host))
{
    second.Reload(backend, package);
    Invoke();
}

Invoke();
first.Reload(backend, package);
Invoke();

void Invoke()
{
    if (!ModDispatch.TryInvoke(hook, null, [],
        (_, _) => throw new InvalidOperationException("No array-pool callback."), out _))
    {
        throw new InvalidOperationException("No active array-pool callback.");
    }
}
