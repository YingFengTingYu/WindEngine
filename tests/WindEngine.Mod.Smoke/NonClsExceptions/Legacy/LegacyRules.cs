using System;
using System.Runtime.CompilerServices;

[assembly: RuntimeCompatibility(WrapNonExceptionThrows = false)]

public static class LegacyRules
{
    public static string Classify(Action run)
    {
        try { run(); return "normal"; }
        catch (Exception) { return "exception"; }
        catch { return "other"; }
    }
}
