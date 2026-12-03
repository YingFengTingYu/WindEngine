using System.Diagnostics;
using System.Runtime.CompilerServices;

#if OTHER_SYMBOLS
#line 101
#endif
public static class SymbolCases
{
    public static string Observe()
    {
        return "first=" + Current(false) + "; second=" + Current(true) + "; exception=" + ExceptionFrame() +
            "; noFileInfo=" + Describe(new StackFrame(false));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string Current(bool second)
    {
        if (second)
        {
            return Describe(new StackFrame(true));
        }

        return Describe(new StackTrace(true).GetFrame(0)!);
    }

    private static string ExceptionFrame()
    {
        try { Fail(); }
        catch (InvalidOperationException ex) { return Describe(new StackTrace(ex, true).GetFrame(0)!); }
        return "missing exception";
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Fail()
    {
        throw new InvalidOperationException("sample");
    }

    private static string Describe(StackFrame frame) =>
        ((frame.GetFileName()?.EndsWith("SymbolCases.cs") == true) ? "SymbolCases.cs" : "none") +
        "/" + frame.GetFileLineNumber() + "/" + frame.GetFileColumnNumber();
}
