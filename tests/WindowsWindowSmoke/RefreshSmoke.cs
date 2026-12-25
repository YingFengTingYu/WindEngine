using System.Runtime.InteropServices;
using WindEngine.Platforms.Windows;

internal static class RefreshSmoke
{
    internal static void Run()
    {
        CheckModes();
        CheckEntryPoints();
        Console.WriteLine("PASS Windows refresh modes and fallbacks.");
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int DisableVirtualization();
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int BoostClock(int enable);

    private static void CheckEntryPoints()
    {
        List<string> lookups = [];
        List<int> requests = [];
        int disabled = 0, disableResult = 0, boostResult = 0;
        DisableVirtualization disable = () => { disabled++; return disableResult; };
        BoostClock boost = enable => { requests.Add(enable); return boostResult; };
        nint Lookup(string library, string name)
        {
            lookups.Add(name);
            return (library, name) switch
            {
                ("dxgi.dll", "DXGIDisableVBlankVirtualization") => Marshal.GetFunctionPointerForDelegate(disable),
                ("dcomp.dll", "DCompositionBoostCompositorClock") => Marshal.GetFunctionPointerForDelegate(boost),
                _ => throw new InvalidOperationException(name)
            };
        }

        foreach (int build in new[] { 7601, 19045, 21999, 22000, 22501 })
        {
            var old = new Win32Compositor(required => build >= required, Lookup);
            Check(!old.Prepare(true) && !old.SetBoost(true) && lookups.Count == 0);
        }
        var optOut = new Win32Compositor(_ => true, Lookup);
        Check(!optOut.Prepare(false) && !optOut.Prepare(true) && lookups.Count == 0);
        foreach (var missing in new[] { "dxgi.dll", "dcomp.dll" })
        {
            var partial = new Win32Compositor(_ => true, (lib, symbol) => lib == missing ? 0 : Lookup(lib, symbol));
            Check(!partial.Prepare(true) && disabled == 0);
        }
        disableResult = -1;
        var rejected = new Win32Compositor(_ => true, Lookup);
        Check(!rejected.Prepare(true) && !rejected.SetBoost(true) && disabled == 1);
        Check(!rejected.Prepare(true) && disabled == 1);
        disableResult = 0;
        lookups.Clear();
        var process = new Win32Compositor(required => required <= 22502, Lookup);
        var first = new Win32DynamicRefresh(0, true, process);
        var second = new Win32DynamicRefresh(0, true, process);
        var excluded = new Win32DynamicRefresh(0, false, process);
        Check(lookups.Count == 2 && disabled == 2 && !excluded.SetBoost(true));
        boostResult = -1;
        Check(!first.SetBoost(true));
        boostResult = 0;
        Check(first.SetBoost(true) && first.SetBoost(true) && second.SetBoost(true));
        Check(first.SetBoost(false) && first.SetBoost(false) && requests.SequenceEqual([1, 1]));
        boostResult = -1;
        Check(!second.SetBoost(false));
        boostResult = 0;
        Check(second.SetBoost(false) && requests.SequenceEqual([1, 1, 0, 0]));
        GC.KeepAlive(disable);
        GC.KeepAlive(boost);
    }

    private static void CheckModes()
    {
        Check(Marshal.SizeOf<Win32RefreshRate.Path>() == 72 && Marshal.SizeOf<Win32RefreshRate.Mode>() == 64);
        Win32RefreshRate.Path path = new()
        {
            TargetAdapter = 71, Target = 29, ModeIndex = 0x1ffff, Flags = 0x19,
            Numerator = 60000, Denominator = 1001
        };
        Win32RefreshRate.Mode[] modes = [default, new()
        {
            Type = 2, Adapter = 71, Id = 29, VSyncNumerator = 120000, VSyncDenominator = 1001
        }];
        Win32RefreshRate Read() => Win32RefreshRate.Read(path, modes, true);
        var normal = new Win32RefreshRate(60000d / 1001);
        var dynamicMode = new Win32RefreshRate(normal.Nominal, 120000d / 1001);
        Check(Read() == dynamicMode);
        Check(Win32RefreshRate.Read(path, modes, false) == normal);
        path.Flags = 0x9;
        Check(Read() == normal);
        path.Flags = 0x11;
        Check(Read() == normal);
        path.ModeIndex = 1;
        Check(Read() == dynamicMode);
        modes[1].Type = 1;
        Check(Read() == normal);
        modes[1].Type = 2;
        modes[1].Id++;
        Check(Read() == normal);
        modes[1].Id--;
        modes[1].Adapter++;
        Check(Read() == normal);
        modes[1].Adapter--;
        modes[1].VSyncDenominator = 0;
        Check(Read() == normal);
        path.Denominator = 0;
        Check(Read() == default);
    }

    private static void Check(bool ok, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ok))] string expression = "")
    {
        if (!ok) throw new InvalidOperationException(expression);
    }
}
