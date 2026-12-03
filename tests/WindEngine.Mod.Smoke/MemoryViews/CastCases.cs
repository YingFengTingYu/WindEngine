using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static partial class MemoryViews
{
    public static void CastWritable()
    {
        byte[] buffer = [1, 2, 3, 4, 5, 6];
        Span<uint> words = MemoryMarshal.Cast<byte, uint>(buffer.AsSpan(1, 5));
        Require(words.Length == 1 && words[0] == 0x05040302u, "unaligned offset and complete words only");
        words[0] = 0x88776655u;
        Require(buffer[0] == 1 && buffer[1] == 0x55 && buffer[4] == 0x88 && buffer[5] == 6, "write through without touching adjacent bytes");
        buffer[2] = 0x22;
        Require(words[0] == 0x88772255u, "typed cast reads latest byte write");
        Console.WriteLine("pass:CastWritable");
    }

    public static void CastReadOnly()
    {
        uint[] words = [0xAABBCCDDu, 0x11223344u, 0x55667788u];
        ReadOnlySpan<uint> input = words.AsSpan(1, 2);
        ReadOnlySpan<ushort> words16 = MemoryMarshal.Cast<uint, ushort>(input);
        Require(words16.Length == 4 && words16[0] == 0x3344 && words16[3] == 0x5566, "read-only cast width and offset");
        words[1] = 0xAAAAFFFFu;
        Require(words16[0] == 0xFFFF && words16[1] == 0xAAAA, "read-only cast observes source write");
        ReadOnlySpan<byte> text = MemoryMarshal.Cast<char, byte>("X\u2603Z".AsSpan(1, 1));
        Require(text.Length == 2 && text[0] == 0x03 && text[1] == 0x26, "string cast exposes UTF-16 code unit");
        Console.WriteLine("pass:CastReadOnly");
    }

    public static void CastNested()
    {
        uint[] storage = [0x99887766u, 0x44332211u, 0xA4A3A2A1u, 0x18171615u];
        Span<byte> bytes = MemoryMarshal.Cast<uint, byte>(storage.AsSpan(1, 2));
        Span<ushort> shorts = MemoryMarshal.Cast<byte, ushort>(bytes.Slice(1, 6));
        ReadOnlySpan<ushort> readOnly = shorts.Slice(1);
        ReadOnlySpan<byte> view = MemoryMarshal.Cast<ushort, byte>(readOnly);
        Require(view.Length == 4 && view[0] == 0x44 && view[3] == 0xA3, "offsets compose across casts and slices");
        shorts[1] = 0xBAEF;
        Require(view[0] == 0xEF && view[1] == 0xBA && storage[1] == 0xEF332211u && storage[2] == 0xA4A3A2BAu,
            "unaligned write crosses the original element boundary");
        storage[2] = 0xC4C3C2C1u;
        Require(view[1] == 0xC1 && view[3] == 0xC3 && bytes[7] == 0xC4, "both casts retain the original owner");
        Require(storage[0] == 0x99887766u && storage[3] == 0x18171615u, "surrounding words untouched");
        Console.WriteLine("pass:CastNested");
    }

    public static void CastPaddedStruct()
    {
        var values = new Padded[2];
        values[0].Tag = 7;
        values[0].Number = 0x44332211;
        values[1].Tag = 9;
        Span<byte> bytes = MemoryMarshal.Cast<Padded, byte>(values.AsSpan());
        Require(bytes.Length == 16 && bytes[0] == 7 && bytes[4] == 0x11 && bytes[8] == 9, "implicit padding contributes to managed size");
        bytes[3] = 0xAB;
        bytes[4] = 0xEE;
        Require(values[0].Number == 0x443322EE, "typed field observes cast write");
        values[0].Tag = 8;
        values[0].Number = 0x12345678;
        Require(bytes[0] == 8 && bytes[3] == 0xAB && bytes[7] == 0x12, "field writes preserve actual padding bytes");
        var readOnly = MemoryMarshal.Cast<byte, Padded>((ReadOnlySpan<byte>)bytes.Slice(8));
        values[1].Number = 37;
        Require(readOnly.Length == 1 && readOnly[0].Tag == 9 && readOnly[0].Number == 37, "padded destination still aliases source");
        Console.WriteLine("pass:CastPaddedStruct");
    }

    public static void CastRejectsReferences()
    {
        Expect<ArgumentException>(static () => _ = MemoryMarshal.Cast<ReferenceField, byte>(new ReferenceField[1].AsSpan()),
            "managed-reference source field must be rejected");
        Expect<ArgumentException>(static () => _ = MemoryMarshal.Cast<NestedReference, byte>(Span<NestedReference>.Empty),
            "nested managed-reference source field must be rejected even when empty");
        Expect<ArgumentException>(static () => _ = MemoryMarshal.Cast<byte, NestedReference>(ReadOnlySpan<byte>.Empty),
            "nested managed-reference destination field must be rejected even when empty");
        Console.WriteLine("pass:CastRejectsReferences");
    }

    public static void CastTupleFieldAliases()
    {
        (byte, int)[] values = [(0x55, 0x11223344), (0x66, 0x22334455)];
        Span<byte> bytes = MemoryMarshal.Cast<(byte, int), byte>(values.AsSpan());
        ref var row = ref values[0];
        ref byte first = ref Unsafe.As<(byte, int), byte>(ref row);
        ref int number = ref row.Item2;
        ref byte low = ref Unsafe.As<int, byte>(ref number);
        int tagOffset = (int)Unsafe.ByteOffset(ref first, ref row.Item1);
        int numberOffset = (int)Unsafe.ByteOffset(ref first, ref low);
        Require(bytes[tagOffset] == 0x55 && bytes[numberOffset] == 0x44, "field offsets identify the data in the byte view");

        ref int castNumber = ref MemoryMarshal.Cast<byte, (byte, int)>(bytes)[0].Item2;
        Require(Unsafe.AreSame(ref number, ref castNumber) && Unsafe.AreSame(ref low, ref bytes[numberOffset]),
            "typed and byte views share the same field address");
        Require(!Unsafe.AreSame(ref number, ref values[1].Item2), "corresponding fields in separate elements have different addresses");
        Require(Unsafe.ByteOffset(ref low, ref first) == -numberOffset, "offset between the same addresses in reverse order");

        int padding = 0;
        while (padding == tagOffset || (uint)(padding - numberOffset) < sizeof(int)) padding++;
        bytes[padding] = 0xAB;
        low = 0x77;
        Require(castNumber == 0x11223377 && bytes[padding] == 0xAB, "writing through a field byte preserves padding");
        castNumber = 0x55667788;
        Require(number == 0x55667788 && bytes[numberOffset] == 0x88 && bytes[padding] == 0xAB,
            "writing a reinterpreted field updates the same value and leaves padding in place");

        (string, int)[] references = [("old", 1)];
        ref string text = ref references[0].Item1;
        Require(Unsafe.AreSame(ref text, ref references[0].Item1), "typed reference fields keep their address");
        text = "new";
        Require(references[0].Item1 == "new", "typed reference field writes through");
        Expect<ArgumentException>(static () => _ = MemoryMarshal.Cast<(string, int), byte>(Span<(string, int)>.Empty),
            "reference-containing tuple has no byte view");
        Console.WriteLine("pass:CastTupleFieldAliases");
    }

    public static void CastNullableTupleFields()
    {
        const int initial = 0x11223344;
        const int replacement = 0x55667788;
        (int?, byte)[] values = [(initial, 0xAB)];
        Span<byte> bytes = MemoryMarshal.Cast<(int?, byte), byte>(values.AsSpan());
        ref byte first = ref Unsafe.As<(int?, byte), byte>(ref values[0]);
        ref byte hasValue = ref Unsafe.As<int?, byte>(ref values[0].Item1);
        int flag = (int)Unsafe.ByteOffset(ref first, ref hasValue);
        int payload = -1;
        for (int i = flag + 1; i <= bytes.Length - sizeof(int); i++)
        {
            if (BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(i, sizeof(int))) == initial) payload = i;
        }
        Require(bytes[flag] == 1 && payload > flag + 1, "nullable has a tag, padding and a payload");

        hasValue = 0;
        bytes[payload - 1] = 0xCD;
        BinaryPrimitives.WriteInt32LittleEndian(bytes.Slice(payload, sizeof(int)), replacement);
        object? absent = values[0].Item1;
        Require(!values[0].Item1.HasValue && absent == null, "clearing the tag yields an empty nullable and boxes to null");
        Require(values[0].Item1.GetValueOrDefault() == replacement && values[0].Item1.GetValueOrDefault(-1) == -1,
            "the parameterless overload reads the payload and the explicit overload uses the fallback");
        ReadOnlySpan<(int?, byte)> projected = MemoryMarshal.Cast<byte, (int?, byte)>((ReadOnlySpan<byte>)bytes);
        Require(!projected[0].Item1.HasValue && projected[0].Item1.GetValueOrDefault() == replacement,
            "a read-only byref into a byte-backed tuple reads the same payload");
        values[0].Item2 = 0xEF;
        Require(bytes[payload - 1] == 0xCD && BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(payload, sizeof(int))) == replacement,
            "an unrelated typed field write preserves the empty nullable's bytes");
        (int?, byte)[] copy = [values[0]];

        bytes[flag] = 1;
        object? present = values[0].Item1;
        Require(present is int unboxed && unboxed == replacement && values[0].Item2 == 0xEF,
            "restoring the tag reads and boxes the new payload");
        Require(!copy[0].Item1.HasValue && copy[0].Item1.GetValueOrDefault() == replacement,
            "copying the parent preserves its payload without sharing the source's flag");
        Console.WriteLine("pass:CastNullableTupleFields");
    }

    public static void CastStackAndEmpty()
    {
        Span<byte> bytes = stackalloc byte[] { 1, 2, 3, 4, 5 };
        Span<ushort> words = MemoryMarshal.Cast<byte, ushort>(bytes);
        Require(words.Length == 2 && words[1] == 0x0403, "cast truncates one trailing stack byte");
        words[1] = 0x6050;
        Require(bytes[2] == 0x50 && bytes[3] == 0x60 && bytes[4] == 5, "stackalloc storage aliases its cast");
        Require(MemoryMarshal.Cast<byte, int>(bytes.Slice(3)).IsEmpty, "short source casts to zero elements");
        Require(MemoryMarshal.Cast<byte, ushort>(default(Span<byte>)).Length == 0, "default writable source");
        Require(MemoryMarshal.Cast<int, byte>(default(ReadOnlySpan<int>)).Length == 0, "default read-only source");
        try
        {
            _ = words[2];
            throw new InvalidOperationException("partial word was readable");
        }
        catch (IndexOutOfRangeException) { }
        Console.WriteLine("pass:CastStackAndEmpty");
    }

    public static void CastAfterCollection()
    {
        Span<uint> cast = CreateDetachedCast();
        GC.Collect();
        Require(cast[0] == 0x05040302u, "cast keeps array storage alive");
        cast[0] = 0x11223344u;
        Span<byte> bytes = MemoryMarshal.Cast<uint, byte>(cast);
        Require(bytes[0] == 0x44 && bytes[3] == 0x11, "detached cast remains writable");
        Console.WriteLine("pass:CastAfterCollection");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Span<uint> CreateDetachedCast() => MemoryMarshal.Cast<byte, uint>(new byte[] { 1, 2, 3, 4, 5 }.AsSpan(1));

    public static void CastGuid()
    {
        Guid[] values = [new(0x22334455, 0x6677, unchecked((short)0x8899), 1, 2, 3, 4, 5, 6, 7, 8)];
        Span<byte> bytes = MemoryMarshal.Cast<Guid, byte>(values.AsSpan());
        Require(bytes.Length == 16 && bytes[0] == 0x55 && bytes[7] == 0x88 && bytes[15] == 8, "Guid layout includes all fields");
        bytes[0] = 0x33;
        Require(values[0].ToString() == "22334433-6677-8899-0102-030405060708", "byte write updates Guid field");
        Span<Guid> guid = MemoryMarshal.Cast<byte, Guid>(bytes);
        guid[0] = Guid.Empty;
        Require(values[0] == Guid.Empty && bytes[0] == 0 && bytes[15] == 0, "Guid cast writes through to both views");
        values[0] = new(0x123456, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        Require(bytes[0] == 0x56 && guid[0] == values[0], "both views observe Guid replacement");
        Console.WriteLine("pass:CastGuid");
    }

    public static void CastDateTime()
    {
        DateTime[] values = [new(0x11223344, DateTimeKind.Utc)];
        Span<ulong> words = MemoryMarshal.Cast<DateTime, ulong>(values.AsSpan());
        Require(words.Length == 1 && words[0] == 0x4000000011223344UL, "DateTime layout includes its kind bits");
        words[0] = 0x4000000022334455UL;
        Require(values[0].Ticks == 0x22334455L && values[0].Kind == DateTimeKind.Utc, "cast preserves DateTime kind on tick update");
        values[0] = new(0x55667788, DateTimeKind.Unspecified);
        Require(words[0] == 0x55667788UL, "cast reads new DateTime ticks and kind");
        Console.WriteLine("pass:CastDateTime");
    }

    public static void CastTimeSpan()
    {
        TimeSpan[] values = [new(0x11223344)];
        Span<long> words = MemoryMarshal.Cast<TimeSpan, long>(values.AsSpan());
        Require(words.Length == 1 && words[0] == 0x11223344L, "TimeSpan layout exposes its ticks");
        words[0] = 0x22334455L;
        Require(values[0].Ticks == 0x22334455L, "cast writes TimeSpan ticks");
        values[0] = new(0x55667788);
        Require(words[0] == 0x55667788L, "cast reads updated TimeSpan ticks");
        Console.WriteLine("pass:CastTimeSpan");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Padded
    {
        public byte Tag;
        public int Number;
    }

    private struct ReferenceField(string text)
    {
        public string Text = text;
    }

    private struct NestedReference(ReferenceField field)
    {
        public ReferenceField Field = field;
    }
}
