using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DeepTuple = System.ValueTuple<byte, long, byte, short, int, byte, byte,
    System.ValueTuple<byte, long, byte, int, byte, short, byte, System.ValueTuple<byte, long>>>;
using MixedTuple = System.ValueTuple<byte, long, byte>;
using NonTupleRest = System.ValueTuple<byte, long, byte, short, int, byte, byte, TupleLayouts.PackedField>;
using ReferenceRest = System.ValueTuple<byte, long, byte, short, int, byte, byte,
    System.ValueTuple<TupleLayouts.ReferenceField>>;

public static class TupleLayouts
{
    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(Arities): Arities(); break;
            case nameof(ScalarKinds): ScalarKinds(); break;
            case nameof(NestedRest): NestedRest(); break;
            case nameof(MixedAliasing): MixedAliasing(); break;
            case nameof(NestedAliasing): NestedAliasing(); break;
            case nameof(CrossElementAliasing): CrossElementAliasing(); break;
            case nameof(ReferenceRejection): ReferenceRejection(); break;
            case nameof(AfterCollection): AfterCollection(); break;
            default: throw new ArgumentException(nameof(args));
        }
    }

    public static void Arities()
    {
        Observe("empty", default(ValueTuple));
        Observe("arity1", new ValueTuple<short>(0x31), 0x31);
        Observe("arity2", ((byte)0x31, 0x32L), 0x31, 0x32);
        Observe("arity3", ((byte)0x31, 0x32L, (byte)0x33), 0x31, 0x32, 0x33);
        Observe("arity4", ((byte)0x31, 0x32L, (byte)0x33, (short)0x34), 0x31, 0x32, 0x33, 0x34);
        Observe("arity5", ((byte)0x31, 0x32L, (byte)0x33, (short)0x34, 0x35), 0x31, 0x32, 0x33, 0x34, 0x35);
        Observe("arity6", ((byte)0x31, 0x32L, (byte)0x33, (short)0x34, 0x35, (byte)0x36),
            0x31, 0x32, 0x33, 0x34, 0x35, 0x36);
        Observe("arity7", ((byte)0x31, 0x32L, (byte)0x33, (short)0x34, 0x35, (byte)0x36, (byte)0x37),
            0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0x37);
        Observe("arity8", ((byte)0x31, 0x32L, (byte)0x33, (short)0x34, 0x35, (byte)0x36, (byte)0x37, (short)0x38),
            0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0x37, 0x38);
    }

    public static void ScalarKinds()
    {
        Observe("native", ((byte)0x41, (nint)0x42, (short)0x43, (nuint)0x44, 0x45L, 0x46),
            0x41, 0x42, 0x43, 0x44, 0x45, 0x46);
        Observe("scalar", ((sbyte)0x51, true, '\u0052', SmallCode.Mark, 0x54UL, 0x55u),
            0x51, 1, 0x52, 0x53, 0x54, 0x55);
        Observe("float", ((byte)0x61, 1.0, (short)0x62, 2.0f, (ushort)0x63), 0x61, 0x3F, 0x62, 0x40, 0x63);
        Observe("empty-field", ((byte)0x64, default(ValueTuple), 0x65L, (byte)0x66), 0x64, 0x65, 0x66);
        Observe("inline-fields", ((byte)0x67, new PackedField { Tag = 0x68, Code = 0x69 }, 0x6AL,
            new LongField { Number = 0x6B }, (byte)0x6C), 0x67, 0x68, 0x69, 0x6A, 0x6B, 0x6C);
    }

    public static void NestedRest()
    {
        Observe("deep-rest", NewDeepTuple(), 0x71, 0x72, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78,
            0x79, 0x7A, 0x7B, 0x7C, 0x7D, 0x7E, 0x7F, 0x80);
        Observe("nested-item", ((byte)0x81, ((byte)0x82, 0x83L, (short)0x84), 0x85L, (byte)0x86),
            0x81, 0x82, 0x83, 0x84, 0x85, 0x86);
        Observe("struct-rest", new NonTupleRest
        {
            Item1 = 0x91, Item2 = 0x92, Item3 = 0x93, Item4 = 0x94,
            Item5 = 0x95, Item6 = 0x96, Item7 = 0x97, Rest = new PackedField { Tag = 0x98, Code = 0x99 }
        }, 0x91, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99);
        Observe("envelope", NewEnvelope(), 0xA1, 0xA2, 0xA3, 0x71, 0x72, 0x73, 0x74, 0x75, 0x76,
            0x77, 0x78, 0x79, 0x7A, 0x7B, 0x7C, 0x7D, 0x7E, 0x7F, 0x80, 0xA4);
    }

    public static void MixedAliasing()
    {
        MixedTuple[] values = [new(0xA1, 0xA2, 0xA3), new(0xA4, 0xA5, 0xA6), new(0xA7, 0xA8, 0xA9)];
        Span<byte> bytes = MemoryMarshal.Cast<MixedTuple, byte>(values.AsSpan(1, 1));
        int first = FindMarker(bytes, 0xA4);
        int number = FindMarker(bytes, 0xA5);
        int last = FindMarker(bytes, 0xA6);
        int padding = FindPadding(bytes.Length, first, number, last);
        bytes[padding] = 0xD1;

        BinaryPrimitives.WriteInt64LittleEndian(bytes.Slice(number, sizeof(long)), 0x1122334455667788L);
        bytes[first] = 0xB4;
        Require(values[1].Item1 == 0xB4 && values[1].Item2 == 0x1122334455667788L && values[1].Item3 == 0xA6,
            "byte writes reach the declared tuple fields");

        Span<MixedTuple> writable = MemoryMarshal.Cast<byte, MixedTuple>(bytes);
        ReadOnlySpan<MixedTuple> readOnly = MemoryMarshal.Cast<byte, MixedTuple>((ReadOnlySpan<byte>)bytes);
        Require(writable.Length == 1 && readOnly.Length == 1, "reverse casts use the tuple stride");
        writable[0].Item2 = 0x2132435465768798L;
        values[1].Item3 = 0xB6;
        Require(readOnly[0].Item1 == 0xB4 && readOnly[0].Item2 == 0x2132435465768798L && readOnly[0].Item3 == 0xB6,
            "typed writes are visible through a preexisting read-only view");
        Require(BinaryPrimitives.ReadInt64LittleEndian(bytes.Slice(number, sizeof(long))) == 0x2132435465768798L &&
            bytes[last] == 0xB6 && bytes[padding] == 0xD1, "typed writes preserve padding and alias the bytes");
        Require(values[0].Item1 == 0xA1 && values[0].Item2 == 0xA2 && values[0].Item3 == 0xA3 &&
            values[2].Item1 == 0xA7 && values[2].Item2 == 0xA8 && values[2].Item3 == 0xA9,
            "slicing and writes preserve adjacent tuples");

        writable[0] = new MixedTuple(0xC4, 0xC5, 0xC6);
        Require(values[1].Item1 == 0xC4 && readOnly[0].Item2 == 0xC5 && bytes[last] == 0xC6,
            "whole tuple replacement bridges both views");
        Console.WriteLine("pass:MixedAliasing");
    }

    public static void NestedAliasing()
    {
        TupleEnvelope[] values = [NewEnvelope()];
        Span<byte> bytes = MemoryMarshal.Cast<TupleEnvelope, byte>(values.AsSpan());
        int head = FindMarker(bytes, 0xA1);
        int nestedNumber = FindMarker(bytes, 0xA3);
        int restNumber = FindMarker(bytes, 0x80);
        int tail = FindMarker(bytes, 0xA4);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.Slice(restNumber, sizeof(long)), 0x123456789ABCDEF0L);
        Require(values[0].Deep.Rest.Rest.Item2 == 0x123456789ABCDEF0L && values[0].Deep.Rest.Item2 == 0x79,
            "raw write reaches the deepest declared Rest field");

        Span<TupleEnvelope> writable = MemoryMarshal.Cast<byte, TupleEnvelope>(bytes);
        ReadOnlySpan<TupleEnvelope> readOnly = MemoryMarshal.Cast<byte, TupleEnvelope>((ReadOnlySpan<byte>)bytes);
        writable[0].Nested.Item2 = 0x2132435465768798L;
        values[0].Deep.Rest.Rest.Item2 = 0x1223344556677889L;
        Require(BinaryPrimitives.ReadInt64LittleEndian(bytes.Slice(nestedNumber, sizeof(long))) == 0x2132435465768798L &&
            BinaryPrimitives.ReadInt64LittleEndian(bytes.Slice(restNumber, sizeof(long))) == 0x1223344556677889L,
            "typed writes use the nested physical offsets");
        Require(readOnly[0].Deep.Rest.Rest.Item2 == 0x1223344556677889L &&
            readOnly[0].Deep.Item1 == 0x71 && readOnly[0].Deep.Rest.Item1 == 0x78 &&
            readOnly[0].Deep.Rest.Rest.Item1 == 0x7F && bytes[head] == 0xA1 && bytes[tail] == 0xA4,
            "nested writes preserve other tuple fields and enclosing fields");
        Console.WriteLine("pass:NestedAliasing");
    }

    public static void CrossElementAliasing()
    {
        MixedTuple[] values = [new(0xA1, 0xA2, 0xA3), new(0xA4, 0xA5, 0xA6), new(0xA7, 0xA8, 0xA9)];
        Span<byte> bytes = MemoryMarshal.Cast<MixedTuple, byte>(values.AsSpan());
        int stride = bytes.Length / values.Length;
        ReadOnlySpan<byte> original = bytes.Slice(0, stride);
        int first = FindMarker(original, 0xA1);
        int number = FindMarker(original, 0xA2);
        int last = FindMarker(original, 0xA3);
        Span<byte> shifted = bytes.Slice(stride - 1, stride + 1);
        Span<MixedTuple> writable = MemoryMarshal.Cast<byte, MixedTuple>(shifted);
        ReadOnlySpan<MixedTuple> readOnly = MemoryMarshal.Cast<byte, MixedTuple>((ReadOnlySpan<byte>)shifted);
        Require(writable.Length == 1 && readOnly.Length == 1, "unaligned reverse casts truncate partial elements");

        writable[0] = new MixedTuple(0xB1, 0x1122334455667788L, 0xB3);
        Require(shifted[first] == 0xB1 && shifted[last] == 0xB3 &&
            BinaryPrimitives.ReadInt64LittleEndian(shifted.Slice(number, sizeof(long))) == 0x1122334455667788L,
            "unaligned tuple replacement writes across the original array element boundary");
        shifted[first] = 0xB4;
        shifted[last] = 0xB6;
        Require(readOnly[0].Item1 == 0xB4 && readOnly[0].Item2 == 0x1122334455667788L && readOnly[0].Item3 == 0xB6,
            "unaligned readonly tuple follows the byte updates");
        Require(values[2].Item1 == 0xA7 && values[2].Item2 == 0xA8 && values[2].Item3 == 0xA9,
            "cross-element replacement preserves the trailing tuple");
        Console.WriteLine("pass:CrossElementAliasing");
    }

    public static void ReferenceRejection()
    {
        Require(RuntimeHelpers.IsReferenceOrContainsReferences<(byte, string)>(), "direct tuple reference is tracked");
        Require(RuntimeHelpers.IsReferenceOrContainsReferences<ReferenceRest>(), "managed reference in Rest is tracked");
        Require(!RuntimeHelpers.IsReferenceOrContainsReferences<DeepTuple>(), "unmanaged Rest remains castable");
        ExpectArgument(static () => _ = MemoryMarshal.Cast<(byte, string), byte>(new (byte, string)[1].AsSpan()));
        ExpectArgument(static () => _ = MemoryMarshal.Cast<ReferenceRest, byte>(ReadOnlySpan<ReferenceRest>.Empty));
        ExpectArgument(static () => _ = MemoryMarshal.Cast<byte, (byte, string)>(Span<byte>.Empty));
        ExpectArgument(static () => _ = MemoryMarshal.Cast<byte, ReferenceRest>(ReadOnlySpan<byte>.Empty));
        Console.WriteLine("pass:ReferenceRejection");
    }

    public static void AfterCollection()
    {
        Span<byte> bytes = DetachedBytes();
        GC.Collect();
        Span<MixedTuple> values = MemoryMarshal.Cast<byte, MixedTuple>(bytes);
        Require(values.Length == 1 && values[0].Item1 == 0xC1 && values[0].Item2 == 0xC2 && values[0].Item3 == 0xC3,
            "byte view retains tuple array storage across collection");
        values[0].Item3 = 0xC4;
        Require(FindMarker(bytes, 0xC4) >= 0, "the retained tuple alias remains writable");
        Console.WriteLine("pass:AfterCollection");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Span<byte> DetachedBytes()
    {
        MixedTuple[] values = [new(0xC1, 0xC2, 0xC3)];
        return MemoryMarshal.Cast<MixedTuple, byte>(values.AsSpan());
    }

    private static DeepTuple NewDeepTuple() =>
        ((byte)0x71, 0x72L, (byte)0x73, (short)0x74, 0x75, (byte)0x76, (byte)0x77,
            (byte)0x78, 0x79L, (byte)0x7A, 0x7B, (byte)0x7C, (short)0x7D, (byte)0x7E, (byte)0x7F, 0x80L);

    private static TupleEnvelope NewEnvelope() => new()
    {
        Head = 0xA1,
        Nested = new MixedTuple(0xA2, 0xA3, 0xA5),
        Deep = NewDeepTuple(),
        Tail = 0xA4
    };

    private static void Observe<T>(string name, T value, params byte[] markers) where T : struct
    {
        T[] values = [default, value];
        ReadOnlySpan<byte> bytes = MemoryMarshal.Cast<T, byte>((ReadOnlySpan<T>)values);
        int stride = bytes.Length / values.Length;
        ReadOnlySpan<byte> second = bytes.Slice(stride);
        string line = name + " size=" + Unsafe.SizeOf<T>() + " stride=" + stride + " offsets=";
        for (int i = 0; i < markers.Length; i++)
        {
            if (i > 0) line += ",";
            line += FindMarker(second, markers[i]);
        }
        Console.WriteLine(line);
    }

    private static int FindMarker(ReadOnlySpan<byte> bytes, byte marker)
    {
        int position = -1;
        for (int i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] != marker) continue;
            Require(position < 0, "the physical field marker must be unique");
            position = i;
        }
        Require(position >= 0, "the physical field marker must exist");
        return position;
    }

    private static int FindPadding(int length, int first, int number, int last)
    {
        for (int i = 0; i < length; i++)
        {
            if (i != first && i != last && (i < number || i >= number + sizeof(long))) return i;
        }
        throw new InvalidOperationException("Expected padding in the mixed tuple.");
    }

    private static void ExpectArgument(Action action)
    {
        try
        {
            action();
            throw new InvalidOperationException("MemoryMarshal.Cast accepted a tuple containing a reference.");
        }
        catch (ArgumentException) { }
    }

    private static void Require(bool condition, string contract)
    {
        if (!condition) throw new InvalidOperationException(contract);
    }

    private enum SmallCode : short
    {
        Mark = 0x53
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct PackedField
    {
        public byte Tag;
        public short Code;
    }

    private struct LongField
    {
        public long Number;
    }

    internal struct ReferenceField(string text)
    {
        public string Text = text;
    }

    private struct TupleEnvelope
    {
        public byte Head;
        public MixedTuple Nested;
        public DeepTuple Deep;
        public byte Tail;
    }
}
