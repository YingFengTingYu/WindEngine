using System;
using System.Runtime.InteropServices;

public static class ValueTupleMarshal
{
    public static void Main() => Observe();

    public static void Observe()
    {
        Layout<ValueTuple>("Empty", "Item1");
        Layout<ValueTuple<int>>("One", "Item1");
        Layout<ValueTuple<string>>("OneString", "Item1");
        Layout<ValueTuple<object>>("OneObject", "Item1");
        Layout<ValueTuple<(int, int)>>("OneAutoField", "Item1");
        Layout<(int, int)>("Two", "Item1");
        Layout<EmptyEnvelope>("EmptyEnvelope", nameof(EmptyEnvelope.Tail));
        Layout<OneEnvelope>("OneEnvelope", nameof(OneEnvelope.Tail));
        Layout<OneBoolEnvelope>("OneBoolEnvelope", nameof(OneBoolEnvelope.Tail));
        Layout<OneRefEnvelope>("OneRefEnvelope", nameof(OneRefEnvelope.Tail));
        Layout<ValueTuple<int?>>("OneNullable", "Item1");
        Layout<OneNullableEnvelope>("OneNullableEnvelope", nameof(OneNullableEnvelope.Tail));
        Layout<TwoEnvelope>("TwoEnvelope", nameof(TwoEnvelope.Tail));
        Layout<OneAutoEnvelope>("OneAutoEnvelope", nameof(OneAutoEnvelope.Tail));
        RoundTrip("Empty", 1, default(ValueTuple), _ => "empty");
        RoundTrip("One", 0, new ValueTuple<int>(41), value => value.Item1.ToString());
        RoundTrip("Two", 0, (41, 42), value => value.Item2.ToString());
        RoundTrip("EmptyEnvelope", 3, new EmptyEnvelope { Head = 41, Tail = 42 }, value => value.Head + "/" + value.Tail);
        RoundTrip("OneEnvelope", 12, new OneEnvelope { Head = 41, Tuple = new(42), Tail = 43 },
            value => value.Head + "/" + value.Tuple.Item1 + "/" + value.Tail);
        RoundTrip("OneBoolEnvelope", 12, new OneBoolEnvelope { Head = 41, Tuple = new(true), Tail = 43 },
            value => value.Head + "/" + value.Tuple.Item1 + "/" + value.Tail);
        RoundTrip("OneRefEnvelope", 3 * IntPtr.Size, new OneRefEnvelope { Head = 41, Tuple = new("text"), Tail = 43 },
            value => value.Head + "/" + value.Tuple.Item1 + "/" + value.Tail);
        RoundTrip("OneNullableEnvelope", 16, new OneNullableEnvelope { Head = 41, Tuple = new(42), Tail = 43 },
            value => value.Head + "/" + value.Tuple.Item1.GetValueOrDefault() + "/" + value.Tail);
        RoundTrip("OneNullableEnvelopeEmpty", 16, new OneNullableEnvelope { Head = 41, Tail = 43 },
            value => value.Tuple.Item1.HasValue ? "value" : "empty");
        Record("OneNullableEnvelope.NativeBytes", InspectNullableBytes);
        RoundTrip("TwoEnvelope", 0, new TwoEnvelope { Head = 41, Tuple = (42, 43), Tail = 44 },
            value => value.Head + "/" + value.Tuple.Item1 + "/" + value.Tail);
        RoundTrip("OneAutoEnvelope", 3, new OneAutoEnvelope { Head = 41, Tuple = new((42, 43)), Tail = 44 },
            value => value.Head + "/" + value.Tuple.Item1 + "/" + value.Tail);
    }

    private static void Layout<T>(string name, string field) where T : struct
    {
        Record(name + ".SizeOf", () => Marshal.SizeOf<T>().ToString());
        Record(name + ".SizeOfType", () => Marshal.SizeOf(typeof(T)).ToString());
        Record(name + ".OffsetOf", () => ((long)Marshal.OffsetOf<T>(field)).ToString());
        Record(name + ".OffsetOfType", () => ((long)Marshal.OffsetOf(typeof(T), field)).ToString());
    }

    private static unsafe void RoundTrip<T>(string name, int extent, T value, Func<T, string> read) where T : struct
    {
        byte* bytes = stackalloc byte[65];
        for (int i = 0; i < 64; i++)
        {
            bytes[i] = 0;
        }
        bytes[extent] = 91;
        nint pointer = (nint)bytes;
        Record(name + ".StructureToPtr", () =>
        {
            Marshal.StructureToPtr(value, pointer, false);
            return "ok";
        });
        Record(name + ".PtrToStructure", () => read(Marshal.PtrToStructure<T>(pointer)));
        Record(name + ".DestroyStructure", () =>
        {
            Marshal.DestroyStructure<T>(pointer);
            return "ok";
        });
        if (bytes[extent] != 91) throw new InvalidOperationException(name + " crossed its native extent.");
        Console.WriteLine(name + ".Guard|91");
    }

    private static void Record(string name, Func<string> observe)
    {
        string result;
        try
        {
            result = observe();
        }
        catch (Exception error)
        {
            result = error.GetType().Name;
        }
        Console.WriteLine(name + "|" + result);
    }

    private static unsafe string InspectNullableBytes()
    {
        byte* bytes = stackalloc byte[16];
        for (int i = 0; i < 16; i++)
        {
            bytes[i] = 0;
        }

        var value = new OneNullableEnvelope { Head = 41, Tuple = new(0x04030201), Tail = 43 };
        Marshal.StructureToPtr(value, (nint)bytes, false);
        return bytes[0] == 41 && bytes[4] == 1 && bytes[5] == 0 && bytes[6] == 0 && bytes[7] == 0 &&
            bytes[8] == 1 && bytes[9] == 2 && bytes[10] == 3 && bytes[11] == 4 && bytes[12] == 43
            ? "ok" : "invalid";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EmptyEnvelope { public byte Head; public ValueTuple Tuple; public byte Tail; }

    [StructLayout(LayoutKind.Sequential)]
    private struct OneEnvelope { public byte Head; public ValueTuple<int> Tuple; public byte Tail; }

    [StructLayout(LayoutKind.Sequential)]
    private struct OneBoolEnvelope { public byte Head; public ValueTuple<bool> Tuple; public byte Tail; }

    [StructLayout(LayoutKind.Sequential)]
    private struct OneRefEnvelope { public byte Head; public ValueTuple<string> Tuple; public byte Tail; }

    [StructLayout(LayoutKind.Sequential)]
    private struct OneNullableEnvelope { public byte Head; public ValueTuple<int?> Tuple; public byte Tail; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TwoEnvelope { public byte Head; public (int, int) Tuple; public byte Tail; }

    [StructLayout(LayoutKind.Sequential)]
    private struct OneAutoEnvelope { public byte Head; public ValueTuple<(int, int)> Tuple; public byte Tail; }
}
