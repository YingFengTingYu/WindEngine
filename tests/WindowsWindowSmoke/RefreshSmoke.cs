using System.Runtime.InteropServices;
using WindEngine.Platforms.Windows;

internal static class RefreshSmoke
{
    internal static void Run()
    {
        CheckModes();
        Console.WriteLine("PASS Windows refresh modes and fallbacks.");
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
