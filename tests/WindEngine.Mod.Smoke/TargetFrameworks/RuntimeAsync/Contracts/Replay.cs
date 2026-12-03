using System.Reflection;
using System.Security.Cryptography;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("runtime-async.begin", "System.Int32", ["System.Int32"])]
[assembly: ModHookExport("runtime-async.complete", "System.Void", ["System.Int32"])]
[assembly: ModHookExport("runtime-async.observe", "System.String", ["System.Int32"])]
[assembly: ModHookExport("runtime-async.depth", "System.Int32", ["System.Int32", "System.Int32"])]

internal static class RuntimeAsyncReplay
{
    internal static void Verify(string directory, Assembly host, Action<byte[]>? verifyIl = null, Action<string>? report = null)
    {
        report ??= Console.WriteLine;
        const string filename = "RuntimeAsyncGuest.dll";
        byte[] bytes = File.ReadAllBytes(Path.Combine(directory, filename));
        string sha256 = Convert.ToHexString(SHA256.HashData(bytes));
        string expectedSha256 = File.ReadAllText(Path.Combine(directory, "guest.sha256")).Trim();
        if (!string.Equals(sha256, expectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"CLR guest SHA-256 {expectedSha256} differs from VM guest SHA-256 {sha256}.");
        }

        verifyIl?.Invoke(bytes);
        string[] expected = File.ReadAllLines(Path.Combine(directory, "clr.log"));
        if (expected.Length != Cases.All.Length)
        {
            throw new InvalidOperationException($"Expected {Cases.All.Length} CLR observations, got {expected.Length}.");
        }

        string prefix = host.GetName().Name + ":runtime-async.";
        using var session = new ModSession(host);
        session.Reload(new DotNetModBackend(new DotNetModLimits(100_000, TimeSpan.FromSeconds(3))),
            new ModPackage(filename, new Dictionary<string, byte[]> { [filename] = bytes }));

        for (int index = 0; index < expected.Length; index++)
        {
            var (scenario, expectedBegin, _, completions) = Cases.All[index];
            object? started = Invoke("begin", (int)scenario);
            if (started is not int begin || begin != expectedBegin)
            {
                throw new InvalidOperationException($"{scenario}: interpreter began with {started}. Expected {expectedBegin}.");
            }

            for (int step = 0; step < completions; step++)
            {
                _ = Invoke("complete", (int)scenario);
            }

            object? observe = Invoke("observe", (int)scenario);
            string actual = $"{scenario}|{begin}|{observe}";
            if (actual != expected[index])
            {
                throw new InvalidOperationException($"CLR {expected[index]}, interpreter {actual}.");
            }

            report(actual);
        }

        report($"PASS {expected.Length} runtime async cases matched desktop CLR 11. Guest SHA-256 {sha256}");

        bool depthLimited = false;
        try { _ = Invoke("depth", (int)DepthProbe.Recursion, Cases.RecursiveCalls); }
        catch (Exception error) when (IsDepthFault(error)) { depthLimited = true; }
        if (!depthLimited)
        {
            throw new InvalidOperationException($"Expected a VM depth fault after {Cases.RecursiveCalls} recursive calls.");
        }

        CheckDepthResult(DepthProbe.Recursion, 3);
        string inlineOutcome = "completed";
        try { CheckDepthResult(DepthProbe.InlineContinuation, Cases.InlineContinuations); }
        catch (Exception error) when (IsDepthFault(error)) { inlineOutcome = "reached the VM depth limit"; }
        CheckDepthResult(DepthProbe.InlineContinuation, 3);
        report($"PASS VM depth limit, same-session recovery, and {Cases.InlineContinuations} inline continuations ({inlineOutcome}).");

        void CheckDepthResult(DepthProbe probe, int count)
        {
            object? result = Invoke("depth", (int)probe, count);
            if (result is not int value || value != count)
            {
                throw new InvalidOperationException($"{probe} produced {result}. Expected {count}.");
            }
        }

        object? Invoke(string hook, params object?[] arguments)
        {
            if (ModDispatch.TryInvoke(prefix + hook, null, arguments, (_, _) => null, out var result))
            {
                return result;
            }

            throw new InvalidOperationException($"Missing runtime async {hook} callback.");
        }
    }

    private static bool IsDepthFault(Exception error) => error.ToString().Contains("Managed mod call depth exceeded", StringComparison.Ordinal);
}
