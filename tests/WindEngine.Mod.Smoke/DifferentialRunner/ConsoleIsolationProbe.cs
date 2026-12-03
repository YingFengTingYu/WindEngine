using Hello.Mod;
using Mono.Cecil;
using Mono.Cecil.Cil;
using VmSemantics;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

internal static class ConsoleIsolationProbe
{
    public static void Run(ModPackage guest)
    {
        using var output = new StringWriter { NewLine = "|" };
        using var error = new StringWriter { NewLine = "|" };
        var backend = new DotNetModBackend().WithConsole(output, error);
        var rules = new ScoreRules(0);
        int Invoke() => rules.Award((int)DifferentialCase.ConsoleRedirect);

        using var first = new ModSession(typeof(ScoreRules).Assembly);
        first.Reload(backend, guest);
        if (Invoke() != -1)
        {
            throw new InvalidOperationException("Expected session-local EOF.");
        }

        using (var second = new ModSession(typeof(ScoreRules).Assembly))
        {
            second.Reload(backend, guest);
            if (Invoke() != -1)
            {
                throw new InvalidOperationException("Console input crossed sessions.");
            }
        }
        if (Invoke() != 'g' || output.ToString() != "out|out|" || error.ToString() != "err|err|err!" || error.NewLine != "|")
        {
            throw new InvalidOperationException("Console redirection changed a different session or the game writer.");
        }

        // An optional capability must be checked independently: the VM validates reachable IL on load.
        using var source = new MemoryStream(guest.ReadBytes(guest.EntryPoint).ToArray());
        using var assembly = AssemblyDefinition.ReadAssembly(source);
        var entry = assembly.MainModule.GetType("VmSemantics.DifferentialCases").Methods.Single(m => m.Name == "Evaluate");
        var dimensions = assembly.MainModule.GetType("VmSemantics.ConsoleCases").Methods.Single(m => m.Name == "Dimensions");
        entry.Body = new MethodBody(entry);
        var il = entry.Body.GetILProcessor();
        il.Emit(OpCodes.Call, dimensions);
        il.Emit(OpCodes.Ret);
        using var image = new MemoryStream();
        assembly.Write(image);
        var window = new ModPackage(guest.EntryPoint, new Dictionary<string, byte[]> { [guest.EntryPoint] = image.ToArray() });
        first.Reload(backend.WithConsoleWindow(85, 32), window);
        if (Invoke() != 85032)
        {
            throw new InvalidOperationException("Expected the provided virtual window dimensions.");
        }

        try { first.Reload(backend, window); }
        catch (Exception ex) when (ex.ToString().Contains("System.Console::get_WindowWidth", StringComparison.Ordinal)) { return; }
        throw new InvalidOperationException("Expected the default profile to reject console dimensions.");
    }
}
