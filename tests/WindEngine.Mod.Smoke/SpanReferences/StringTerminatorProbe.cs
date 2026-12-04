using System;
using System.Runtime.InteropServices;

public static partial class SpanReferenceProbe
{
    private struct Utf16TerminatedUnit { public char Value; }

    public static unsafe void StringCastTerminator()
    {
        string text = "(-";
        var suffix = MemoryMarshal.Cast<char, Utf16TerminatedUnit>(text.AsSpan(1));
        Console.WriteLine(suffix.Length);
        fixed (char* original = text)
        fixed (Utf16TerminatedUnit* converted = suffix)
        {
            Console.WriteLine((char*)converted == original + 1);
            Console.WriteLine(converted->Value);
            Console.WriteLine((int)converted[1].Value);
        }
    }

    // Only Wind runs these probes. The backed cast must remain bounded and read-only.
    public static unsafe void StringCastInteriorDefense()
    {
        var inner = MemoryMarshal.Cast<char, Utf16TerminatedUnit>("abc".AsSpan(0, 1));
        fixed (Utf16TerminatedUnit* truncated = inner)
        {
            Console.WriteLine(truncated[1].Value);
        }
    }

    public static unsafe void StringCastTerminatorWriteDefense()
    {
        var text = MemoryMarshal.Cast<char, Utf16TerminatedUnit>("-".AsSpan());
        fixed (Utf16TerminatedUnit* pinned = text)
        {
            pinned[1].Value = '!';
        }
    }
}
