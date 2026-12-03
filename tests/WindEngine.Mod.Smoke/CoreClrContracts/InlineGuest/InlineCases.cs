using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Buffers.Binary;

public static partial class InlineCases
{
    [InlineArray(3)]
    private struct Buffer<T>
    {
        private T first;
        public T First { get => first; set => first = value; }
    }

    private sealed class Holder { public Buffer<int> Values; }
    [InlineArray(300000)]
    private struct TooLarge { private int first; }
    [InlineArray(3), StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Packed { private int first; }
    private struct Packet { public byte Tag; public Packed Payload; }
    private struct Item { public object Tag; public int Score; }
    private struct Coordinates { public int X; public int Y; }
    private struct Pair { public int A; public int B; }
    private readonly struct Key(int value) : IEquatable<Key>
    {
        private readonly int number = value;
        public bool Equals(Key other) => number % 10 == other.number % 10;
    }
    private sealed class ModuloComparer : IEqualityComparer<int>
    {
        public int Calls;
        public bool Equals(int a, int b) { Calls++; return a % 3 == b % 3; }
        public int GetHashCode(int value) => value % 3;
    }
    private struct Mixed
    {
        public byte Header;
        public object Tag;
        public byte Flags;
    }
    private static void Check(bool result)
    {
        if (!result)
        {
            throw new Exception("Inline storage assertion failed.");
        }
    }

    public static void PositiveReplacementAndSlice()
    {
        var holder = new Holder();
        ref int second = ref holder.Values[1];
        Span<int> span = holder.Values;
        var slice = span.Slice(1, 2);
        Buffer<int> next = default;
        next.First = 11;
        next[1] = 22;
        holder.Values = next;
        Check(second == 22 && span[0] == 11 && slice[0] == 22);
        second = 42;
        Check(holder.Values[1] == 42 && next[1] == 22);
        span[0] = 14;
        Check(holder.Values.First == 14);
        int i = 3;
        try { _ = holder.Values[i]; } catch (IndexOutOfRangeException) { return; }
        throw new Exception("Expected span bounds.");
    }

    private static object Read(in Buffer<Item> buffer, int index)
    {
        ReadOnlySpan<Item> items = buffer;
        return items.Slice(1)[index].Tag;
    }

    public static void PositiveNestedReferences()
    {
        object token = new();
        Buffer<Item> input = default;
        input[2].Tag = token;
        input[2].Score = 10;
        Buffer<Item> copy = input;
        copy[2].Score = 42;
        Check(input[2].Score == 10 && copy[2].Score == 42 && ReferenceEquals(Read(in copy, 1), token));
        var array = new Buffer<Item>[1];
        ref Item last = ref array[0][2];
        array[0] = copy;
        Check(ReferenceEquals(last.Tag, token));
        last.Score = 12;
        Check(array[0][2].Score == 12 && copy[2].Score == 42);
        Check(Unsafe.SizeOf<Buffer<Item>>() == 6 * IntPtr.Size);
        var mixed = new Mixed { Header = 1, Tag = token, Flags = 2 };
        Check(Unsafe.SizeOf<Buffer<Mixed>>() == 6 * IntPtr.Size && mixed.Header + mixed.Flags == 3 && ReferenceEquals(mixed.Tag, token));
    }

    public static unsafe void PositiveTransferableBytes()
    {
        var packet = new Packet { Tag = 1 };
        packet.Payload[2] = 42;
        Check(Unsafe.SizeOf<Packet>() == 13 && packet.Tag == 1 && packet.Payload[2] == 42);
        Buffer<int> buffer = default;
        buffer[2] = 0x1234567;
        int* elements = (int*)&buffer;
        Check(elements[2] == 0x1234567);
        elements[1] = 42;
        Check(buffer[1] == 42 && buffer[2] == 0x1234567 && Unsafe.SizeOf<Buffer<int>>() == 12);
        int* interior = &buffer[1];
        interior[-1] = 39;
        Check(interior[1] == 0x1234567 && buffer[0] == 39);
    }

    public static void PositiveBinaryPrimitives()
    {
        byte[] bytes = new byte[12];
        Span<byte> window = bytes.AsSpan(1, 8);
        BinaryPrimitives.WriteUInt32BigEndian(window, 0x12345678U);
        Check(bytes[0] == 0 && bytes[1] == 0x12 && bytes[4] == 0x78);
        Check(BinaryPrimitives.ReadUInt32LittleEndian(window) == 0x78563412U);
        Check(BinaryPrimitives.TryWriteInt64LittleEndian(window, -123456789123));
        Check(BinaryPrimitives.TryReadInt64LittleEndian(window, out var value) && value == -123456789123);
        BinaryPrimitives.WriteDoubleBigEndian(window, -12.625);
        Check(BinaryPrimitives.ReadDoubleBigEndian(window) == -12.625);
        var tiny = window.Slice(0, 1);
        byte first = tiny[0];
        Check(!BinaryPrimitives.TryWriteInt16LittleEndian(tiny, -7) && tiny[0] == first);
        Check(!BinaryPrimitives.TryReadInt16BigEndian(tiny, out short missing) && missing == 0);
        try { _ = BinaryPrimitives.ReadUInt16BigEndian(tiny); }
        catch (ArgumentOutOfRangeException) { return; }
        throw new Exception("Expected a BinaryPrimitives bounds check.");
    }

    public static void PositiveValueReinterpretation()
    {
        Coordinates point = new() { X = 8, Y = 12 };
        ref Pair pair = ref Unsafe.As<Coordinates, Pair>(ref point);
        Check(pair.A == 8 && pair.B == 12);
        pair.B = 42;
        Check(point.Y == 42);
        Coordinates[] points = [point];
        Pair[] aliases = Unsafe.As<Coordinates[], Pair[]>(ref points);
        Check(ReferenceEquals(points, aliases));
    }

    public static void PositiveSequenceEqual()
    {
        Key[] a = [new Key(10), new Key(21)];
        Key[] b = [new Key(20), new Key(1)];
        ReadOnlySpan<Key> keys = a;
        Check(keys.SequenceEqual(b));
        b[1] = new Key(2);
        Check(!keys.SequenceEqual(b));
        int[] first = [1, 5, 3], second = [4, 2, 7];
        var comparer = new ModuloComparer();
        Check(first.AsSpan(0, 2).SequenceEqual(second.AsSpan(0, 2), comparer));
        Check(comparer.Calls == 2 && !first.AsSpan(0, 2).SequenceEqual(second, comparer) && comparer.Calls == 2);
        string[] left = [null, "A"], right = [null, "a"];
        Check(left.AsSpan().SequenceEqual(right, StringComparer.OrdinalIgnoreCase));
    }

    public static void RejectForeignArrayElementAddress()
    {
        Coordinates[] points = [default];
        Pair[] aliases = Unsafe.As<Coordinates[], Pair[]>(ref points);
        aliases[0].B = 12;
    }

    public static void RejectReferenceStructAsBytes()
    {
        Item value = new() { Tag = new(), Score = 0 };
        _ = Unsafe.As<Item, long>(ref value);
    }

    public static void RejectUnrelatedType()
    {
        Buffer<int> values = default;
        Unsafe.As<Buffer<int>, object>(ref values) = new object();
    }

    public static void RejectUntrackedSource()
    {
        int value = 0;
        Unsafe.Add(ref value, 1) = 42;
    }

    public static void RejectEscapingSpan()
    {
        Buffer<int> values = default;
        _ = MemoryMarshal.CreateSpan(ref values[1], 3);
    }

    public static void RejectEscapingAdd()
    {
        Buffer<int> values = default;
        Unsafe.Add(ref values[1], -2) = 42;
    }

    public static void RejectRawReferenceBytes()
    {
        Buffer<object> values = default;
        values[1] = new object();
#pragma warning disable CS8500 // Intentionally invalid for the VM. The runner never passes it to the CLR.
        unsafe { _ = *((byte*)&values + IntPtr.Size); }
#pragma warning restore CS8500
    }

    public static void RejectReadOnlyWrite()
    {
        Buffer<Buffer<int>> values = default;
        ReadOnlySpan<Buffer<int>> readOnly = values;
        ref var alias = ref Unsafe.AsRef(in readOnly[1]);
        alias[0] = 42;
    }

    public static void RejectOversize()
    {
        _ = Unsafe.SizeOf<TooLarge>();
    }

    // Only the VM executes these methods. Their pointer writes are disallowed by its memory model.
    public static unsafe void RejectLiteralStringWrite()
    {
        fixed (char* text = "untouched") { *text = 'x'; }
    }

    public static unsafe void RejectForeignStringWrite()
    {
        fixed (char* text = typeof(InlineCases).Name) { *text = 'x'; }
    }

    public static unsafe void RejectInternedStringWrite()
    {
        var text = new string('w', 9);
        fixed (char* pointer = text)
        {
            _ = string.Intern(text);
            *pointer = 'x';
        }
    }

    public static unsafe void RejectStringTerminatorWrite()
    {
        var text = new string('w', 9);
        fixed (char* pointer = text) { pointer[text.Length] = 'x'; }
    }
}
