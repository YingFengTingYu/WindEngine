using System.Runtime.CompilerServices;

namespace InlineGuestImitation
{
    // The VM-only identity test gives this guest type the exact framework type name in metadata.
    public struct LocalBuffer<T> { public T First; }
}

public static partial class InlineCases
{
    public static void FrameworkInlineWidths()
    {
        Check(Unsafe.SizeOf<InlineArray2<int>>() == 8 && Unsafe.SizeOf<InlineArray3<int>>() == 12 &&
            Unsafe.SizeOf<InlineArray4<int>>() == 16 && Unsafe.SizeOf<InlineArray5<int>>() == 20 &&
            Unsafe.SizeOf<InlineArray6<int>>() == 24 && Unsafe.SizeOf<InlineArray7<int>>() == 28 &&
            Unsafe.SizeOf<InlineArray8<int>>() == 32 && Unsafe.SizeOf<InlineArray9<int>>() == 36 &&
            Unsafe.SizeOf<InlineArray10<int>>() == 40 && Unsafe.SizeOf<InlineArray11<int>>() == 44 &&
            Unsafe.SizeOf<InlineArray12<int>>() == 48 && Unsafe.SizeOf<InlineArray13<int>>() == 52 &&
            Unsafe.SizeOf<InlineArray14<int>>() == 56 && Unsafe.SizeOf<InlineArray15<int>>() == 60 &&
            Unsafe.SizeOf<InlineArray16<int>>() == 64);
        Check(Unsafe.SizeOf<InlineArray5<string>>() == 5 * IntPtr.Size &&
            RuntimeHelpers.IsReferenceOrContainsReferences<InlineArray5<string>>() &&
            !RuntimeHelpers.IsReferenceOrContainsReferences<InlineArray5<int>>());
    }

    public static void FrameworkInlineCopies()
    {
        InlineArray5<string> text = default;
        var identity = new string('a', 3);
        text[0] = identity;
        text[4] = "last";
        object box = text;
        Check(box is InlineArray5<string> && box is not InlineArray2<string>);
        InlineArray5<string> copy = (InlineArray5<string>)box;
        copy[0] = "changed";
        var values = new InlineArray5<string>[2];
        values[1] = text;
        text[4] = "after";
        Check(ReferenceEquals(values[1][0], identity) && ReferenceEquals(text[0], identity) &&
            values[1][4] == "last" && copy[0] == "changed" && values[0][0] == null);
        ReadOnlySpan<string> parts = text;
        Check(string.Join('/', parts) == "aaa////after");
        InlineArray16<InlineArray2<int>> nested = default;
        nested[15][1] = 42;
        var other = nested;
        other[15][1] = 17;
        Check(nested[15][1] == 42 && other[15][1] == 17);
    }

    public static void RejectFrameworkInlineBounds()
    {
        InlineArray5<string> value = default;
        ref string first = ref value[0];
        Unsafe.Add(ref first, 5) = "outside";
    }

    public static void RejectFrameworkInlineBytes()
    {
        InlineArray5<string> value = default;
        Unsafe.As<InlineArray5<string>, long>(ref value) = 1;
    }

    public static void RejectSpoofedFrameworkInline()
    {
        InlineGuestImitation.LocalBuffer<string> value = default;
        Unsafe.As<InlineGuestImitation.LocalBuffer<string>, string>(ref value) = "not an inline array";
    }
}
