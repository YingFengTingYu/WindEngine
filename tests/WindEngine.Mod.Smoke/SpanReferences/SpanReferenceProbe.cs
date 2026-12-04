using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static partial class SpanReferenceProbe
{
    public struct ReferenceRow
    {
        public string? Label;
        public int Score;
    }

    private class Entry { public int Score; }
    private sealed class SpecializedEntry : Entry { }

    [InlineArray(3)]
    private struct InlineScores { private int first; }

    private struct Utf8Unit { public byte Code; }
    private struct Utf16Unit { public char Code; }
    private static ReadOnlySpan<ulong> Thresholds => [1UL, 10UL, 100UL, 1000UL, 10000UL];

    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(ArraySlice): ArraySlice(); break;
            case nameof(InteriorEmpty): InteriorEmpty(); break;
            case nameof(EndEmpty): EndEmpty(); break;
            case nameof(DefaultViews): DefaultViews(); break;
            case nameof(EmptyArray): EmptyArray(); break;
            case nameof(StackAllocation): StackAllocation(); break;
            case nameof(ReadOnlyArray): ReadOnlyArray(); break;
            case nameof(ReadOnlyString): ReadOnlyString(); break;
            case nameof(ReferenceFields): ReferenceFields(); break;
            case nameof(RawByteView): RawByteView(); break;
            case nameof(ReadOnlyRawByteView): ReadOnlyRawByteView(); break;
            case nameof(RawEmptyViews): RawEmptyViews(); break;
            case nameof(PinControl): PinControl(); break;
            case nameof(NullCheckControl): NullCheckControl(); break;
            case nameof(NullIdentityControl): NullIdentityControl(); break;
            case nameof(InlineBuffer): InlineBuffer(); break;
            case nameof(SingleSlotTail): SingleSlotTail(); break;
            case nameof(CovariantArray): CovariantArray(); break;
            case nameof(PointerAlias): PointerAlias(); break;
            case nameof(ReverseSlices): ReverseSlices(); break;
            case nameof(SubtractElements): SubtractElements(); break;
            case nameof(SubtractBackings): SubtractBackings(); break;
            case nameof(BitCastDescriptors): BitCastDescriptors(); break;
            case nameof(AddNativeOffsets): AddNativeOffsets(); break;
            case nameof(NativePointerSlots): NativePointerSlots(); break;
            case nameof(SpanIndexSingleValue): SpanIndexSingleValue(); break;
            case nameof(StringCastTerminator): StringCastTerminator(); break;
            default: throw new ArgumentException("Unknown case.");
        }
    }

    public static void ArraySlice()
    {
        int[] scores = [11, 22, 33, 44];
        var view = scores.AsSpan(1, 2);
        ref int head = ref MemoryMarshal.GetReference(view);
        Console.WriteLine(Unsafe.AreSame(ref head, ref scores[1]));
        Console.WriteLine(head);
        head = 57;
        Console.WriteLine(scores[1]);
        Console.WriteLine(scores[0] == 11 && scores[2] == 33 && scores[3] == 44);
    }

    public static void InteriorEmpty()
    {
        int[] scores = [11, 22, 33, 44];
        var view = scores.AsSpan();
        var empty = view.Slice(2, 0);
        ReadOnlySpan<int> readOnly = empty;
        ref int head = ref MemoryMarshal.GetReference(empty);
        ref int readOnlyHead = ref MemoryMarshal.GetReference(readOnly);
        Console.WriteLine(empty.Length);
        Console.WriteLine(Unsafe.AreSame(ref head, ref scores[2]));
        Console.WriteLine(Unsafe.AreSame(ref head, ref readOnlyHead));
        Console.WriteLine(Unsafe.IsNullRef(ref head));
    }

    public static void EndEmpty()
    {
        int[] scores = [11, 22, 33, 44];
        var view = scores.AsSpan();
        var empty = view.Slice(view.Length, 0);
        ReadOnlySpan<int> readOnly = empty;
        ref int head = ref MemoryMarshal.GetReference(empty);
        ref int readOnlyHead = ref MemoryMarshal.GetReference(readOnly);
        Console.WriteLine(empty.Length);
        Console.WriteLine((int)Unsafe.ByteOffset(ref scores[0], ref head));
        Console.WriteLine(Unsafe.AreSame(ref head, ref readOnlyHead));
        Console.WriteLine(Unsafe.IsNullRef(ref head));
    }

    public static void DefaultViews()
    {
        Span<int> view = default;
        ReadOnlySpan<int> readOnly = default;
        ref int head = ref MemoryMarshal.GetReference(view);
        ref int readOnlyHead = ref MemoryMarshal.GetReference(readOnly);
        Console.WriteLine(Unsafe.IsNullRef(ref head));
        Console.WriteLine(Unsafe.IsNullRef(ref readOnlyHead));
        Console.WriteLine(Unsafe.AreSame(ref head, ref readOnlyHead));
    }

    public static void EmptyArray()
    {
        int[] scores = new int[0];
        Span<int> view = scores;
        var readOnly = (ReadOnlySpan<int>)view;
        ref int head = ref MemoryMarshal.GetReference(view);
        ref int readOnlyHead = ref MemoryMarshal.GetReference(readOnly);
        Console.WriteLine(Unsafe.IsNullRef(ref head));
        Console.WriteLine(Unsafe.AreSame(ref head, ref readOnlyHead));
        Console.WriteLine(Unsafe.AreSame(ref head, ref MemoryMarshal.GetArrayDataReference(scores)));
    }

    public static void StackAllocation()
    {
        Span<int> view = stackalloc int[4];
        view[0] = 7;
        view[1] = 9;
        view[2] = 11;
        view[3] = 13;
        ref int head = ref BorrowedHead(view.Slice(1, 2));
        Console.WriteLine(Unsafe.AreSame(ref head, ref view[1]));
        Console.WriteLine(head);
        head = 27;
        Console.WriteLine(view[1]);
        Console.WriteLine(view[0] == 7 && view[2] == 11 && view[3] == 13);
    }

    private static ref int BorrowedHead(Span<int> view) => ref MemoryMarshal.GetReference(view);

    public static void ReadOnlyArray()
    {
        int[] scores = [6, 8, 10];
        ReadOnlySpan<int> view = scores.AsSpan(1, 2);
        ref int head = ref MemoryMarshal.GetReference(view);
        Console.WriteLine(Unsafe.AreSame(ref head, ref scores[1]));
        Console.WriteLine(head);
        head = 28;
        Console.WriteLine(scores[1]);
        Console.WriteLine(view[0]);
    }

    public static void ReadOnlyString()
    {
        var view = "score".AsSpan().Slice(1, 2);
        ref char head = ref MemoryMarshal.GetReference(view);
        Console.WriteLine(head);
    }

    public static void ReferenceFields()
    {
        var rows = new ReferenceRow[2];
        rows[0].Label = "unchanged";
        rows[1].Label = "original";
        rows[1].Score = 9;
        var view = rows.AsSpan().Slice(1, 1);
        ref ReferenceRow head = ref MemoryMarshal.GetReference(view);
        Console.WriteLine(Unsafe.AreSame(ref head, ref rows[1]));
        Console.WriteLine(head.Label);
        head.Label = "aliased";
        head.Score = 18;
        Console.WriteLine(rows[1].Label);
        Console.WriteLine(rows[1].Score);
        Console.WriteLine(rows[0].Label);
    }

    public static void RawByteView()
    {
        int[] values = [0x01020304, 0x11223344, 0x10203040];
        var bytes = MemoryMarshal.Cast<int, byte>(values.AsSpan(1));
        var slice = bytes.Slice(2, 3);
        ref byte head = ref MemoryMarshal.GetReference(slice);
        Console.WriteLine(Unsafe.AreSame(ref head, ref bytes[2]));
        Console.WriteLine(head);
        head = 0x7F;
        Console.WriteLine(values[1]);
        Console.WriteLine(values[0] == 0x01020304 && values[2] == 0x10203040);
    }

    public static void ReadOnlyRawByteView()
    {
        int[] values = [0x01020304, 0x11223344, 0x10203040];
        ReadOnlySpan<int> source = values.AsSpan(1);
        var bytes = MemoryMarshal.Cast<int, byte>(source).Slice(2, 3);
        ref byte head = ref MemoryMarshal.GetReference(bytes);
        Console.WriteLine(head);
        head = 0x7F;
        Console.WriteLine(values[1]);
        Console.WriteLine(bytes[0]);
    }

    public static void RawEmptyViews()
    {
        int[] values = [0x01020304, 0x11223344, 0x10203040];
        var array = values.AsSpan();
        var bytes = MemoryMarshal.Cast<int, byte>(array);
        var sliceEmpty = bytes.Slice(4, 0);
        var castEmpty = MemoryMarshal.Cast<int, byte>(array.Slice(1, 0));
        ref byte sliceHead = ref MemoryMarshal.GetReference(sliceEmpty);
        ref byte castHead = ref MemoryMarshal.GetReference(castEmpty);
        Console.WriteLine(Unsafe.AreSame(ref sliceHead, ref bytes[4]));
        Console.WriteLine(Unsafe.AreSame(ref sliceHead, ref castHead));
        var truncated = MemoryMarshal.Cast<byte, short>(bytes.Slice(2, 1));
        ref short truncatedHead = ref MemoryMarshal.GetReference(truncated);
        Console.WriteLine(truncated.Length);
        Console.WriteLine(Unsafe.IsNullRef(ref truncatedHead));
        Console.WriteLine(Unsafe.AreSame(ref Unsafe.As<short, byte>(ref truncatedHead), ref bytes[2]));
    }

    public static unsafe void PinControl()
    {
        int[] array = [1, 2, 3, 4];
        var full = array.AsSpan();
        var interior = full.Slice(2, 0);
        ReadOnlySpan<int> end = full.Slice(full.Length, 0);
        Span<int> none = default;
        fixed (int* pointer = full) Console.WriteLine(pointer == null);
        fixed (int* pointer = interior) Console.WriteLine(pointer == null);
        fixed (int* pointer = end) Console.WriteLine(pointer == null);
        fixed (int* pointer = none) Console.WriteLine(pointer == null);
    }

    public static void NullCheckControl()
    {
        Span<int> empty = default;
        ref int none = ref empty.GetPinnableReference();
        Console.WriteLine(Unsafe.IsNullRef(ref none));
    }

    public static void NullIdentityControl()
    {
        Span<int> empty = default;
        ref int none = ref empty.GetPinnableReference();
        Console.WriteLine(Unsafe.AreSame(ref none, ref none));
    }

    public static void InlineBuffer()
    {
        InlineScores scores = default;
        scores[0] = 14;
        scores[1] = 18;
        scores[2] = 26;
        Span<int> view = scores;
        ReadOnlySpan<int> readOnly = view.Slice(1);
        ref int mid = ref MemoryMarshal.GetReference(readOnly);
        Console.WriteLine(Unsafe.AreSame(ref mid, ref scores[1]));
        mid = 42;
        Console.WriteLine(scores[1]);
        ref int end = ref MemoryMarshal.GetReference(view.Slice(3));
        Console.WriteLine((int)Unsafe.ByteOffset(ref scores[0], ref end));
        Console.WriteLine(scores[0] == 14 && scores[2] == 26);
    }

    public static void SingleSlotTail()
    {
        int local = 5;
        var view = new Span<int>(ref local);
        ref int first = ref MemoryMarshal.GetReference(view);
        ref int end = ref MemoryMarshal.GetReference(view.Slice(1));
        Console.WriteLine(Unsafe.AreSame(ref first, ref local));
        Console.WriteLine((int)Unsafe.ByteOffset(ref first, ref end));
        Console.WriteLine(Unsafe.IsNullRef(ref end));

        var rows = new ReferenceRow[2];
        var row = new Span<ReferenceRow>(ref rows[0]);
        ref ReferenceRow rowEnd = ref MemoryMarshal.GetReference(row.Slice(1));
        Console.WriteLine(Unsafe.AreSame(ref rowEnd, ref rows[1]));

        var words = MemoryMarshal.Cast<byte, int>(new byte[8].AsSpan());
        ref int word = ref words[0];
        var raw = new Span<int>(ref word);
        ref int wordEnd = ref MemoryMarshal.GetReference(raw.Slice(1));
        Console.WriteLine((int)Unsafe.ByteOffset(ref word, ref wordEnd));
        Console.WriteLine(Unsafe.AreSame(ref wordEnd, ref words[1]));
    }

    public static void CovariantArray()
    {
        var rows = new[] { new SpecializedEntry { Score = 13 } };
        var view = new ReadOnlySpan<Entry>(rows);
        ref Entry first = ref MemoryMarshal.GetReference(view);
        Console.WriteLine(first.Score);
        first = new SpecializedEntry { Score = 19 };
        Console.WriteLine(rows[0].Score);
    }

    public static unsafe void PointerAlias()
    {
        Span<byte> buffer = stackalloc byte[4];
        buffer[0] = 11;
        buffer[1] = 22;
        buffer[2] = 33;
        buffer[3] = 44;
        ref byte head = ref MemoryMarshal.GetReference(buffer.Slice(1));
        var pointer = (byte*)Unsafe.AsPointer(ref head);
        Console.WriteLine(*pointer);
        pointer[1] = 51;
        Console.WriteLine(buffer[0] == 11 && buffer[1] == 22 && buffer[2] == 51 && buffer[3] == 44);
        ref byte none = ref MemoryMarshal.GetReference(default(Span<byte>));
        Console.WriteLine(Unsafe.AsPointer(ref none) == null);
    }

    public static void ReverseSlices()
    {
        int[] scores = [11, 22, 33, 44, 55, 66];
        scores.AsSpan(1, 4).Reverse();
        Console.WriteLine(scores[1]);
        Console.WriteLine(scores[2]);
        Console.WriteLine(scores[3]);
        Console.WriteLine(scores[4]);
        Console.WriteLine(scores[0] == 11 && scores[5] == 66);

        var rows = new[] { new ReferenceRow { Label = "first", Score = 1 }, new ReferenceRow { Label = "second", Score = 2 } };
        rows.AsSpan().Reverse();
        Console.WriteLine(rows[0].Label);
        Console.WriteLine(rows[1].Score);
    }

    public static void SubtractElements()
    {
        int[] values = [11, 22, 33, 44];
        var numbers = values.AsSpan();
        ref int end = ref MemoryMarshal.GetReference(numbers.Slice(numbers.Length));
        ref int third = ref Unsafe.Subtract(ref end, 2);
        ref int first = ref Unsafe.Subtract(ref third, (nint)2);
        ref int second = ref Unsafe.Subtract(ref third, (nuint)1);
        Console.WriteLine(Unsafe.AreSame(ref first, ref values[0]));
        Console.WriteLine(second);
        Console.WriteLine(Unsafe.AreSame(ref Unsafe.Subtract(ref first, -1), ref second));
        third = 53;
        Console.WriteLine(values[2]);

        var rows = new ReferenceRow[2];
        ref ReferenceRow row = ref Unsafe.Subtract(ref rows[1], 1);
        row.Label = "first";
        Console.WriteLine(rows[0].Label);
        ref int none = ref MemoryMarshal.GetReference(default(Span<int>));
        Console.WriteLine(Unsafe.IsNullRef(ref Unsafe.Subtract(ref none, 0)));
    }

    public static void SubtractBackings()
    {
        Span<int> numbers = stackalloc int[3];
        numbers[1] = 39;
        ref int previous = ref Unsafe.Subtract(ref numbers[2], (nint)1);
        Console.WriteLine(previous);
        previous = 57;
        Console.WriteLine(numbers[1]);

        InlineScores inline = default;
        inline[0] = 18;
        Span<int> view = inline;
        ref int end = ref MemoryMarshal.GetReference(view.Slice(3));
        Console.WriteLine(Unsafe.AreSame(ref Unsafe.Subtract(ref end, (nuint)3), ref inline[0]));

        var text = "score".AsSpan();
        ref char ch = ref MemoryMarshal.GetReference(text.Slice(3));
        Console.WriteLine(Unsafe.Subtract(ref ch, 2));
    }

    private static Span<TTo> BitCast<TFrom, TTo>(Span<TFrom> source) => Unsafe.BitCast<Span<TFrom>, Span<TTo>>(source);

    public static void BitCastDescriptors()
    {
        var buffer = new[] { new Utf8Unit { Code = 3 }, new Utf8Unit { Code = 42 }, new Utf8Unit { Code = 7 } };
        Span<byte> bytes = BitCast<Utf8Unit, byte>(buffer.AsSpan(1));
        Console.WriteLine(bytes.Length);
        Console.WriteLine(bytes[0]);
        bytes[0] = 58;
        Console.WriteLine(buffer[1].Code);

        Span<Utf16Unit> units = stackalloc Utf16Unit[2];
        units[0].Code = 'a';
        var text = BitCast<Utf16Unit, char>(units);
        text[1] = 'z';
        Console.WriteLine(units[1].Code);

        ReadOnlySpan<char> immutable = "score".AsSpan().Slice(1, 2);
        var readonlyBytes = Unsafe.BitCast<ReadOnlySpan<char>, ReadOnlySpan<byte>>(immutable);
        Console.WriteLine(readonlyBytes.Length);
        Console.WriteLine(readonlyBytes[0]);

        var input = buffer.AsSpan();
        ref byte first = ref MemoryMarshal.GetReference(BitCast<Utf8Unit, byte>(input));
        ref byte empty = ref MemoryMarshal.GetReference(BitCast<Utf8Unit, byte>(input.Slice(2, 0)));
        Console.WriteLine((int)Unsafe.ByteOffset(ref first, ref empty));
        var none = BitCast<Utf8Unit, byte>(default);
        Console.WriteLine(Unsafe.IsNullRef(ref MemoryMarshal.GetReference(none)));
    }

    public static void AddNativeOffsets()
    {
        ref ulong start = ref MemoryMarshal.GetReference(Thresholds);
        ref ulong middle = ref Unsafe.Add(ref start, (nint)2);
        ref ulong next = ref Unsafe.Add(ref middle, (nuint)1);
        Console.WriteLine(middle);
        Console.WriteLine(next);
        Console.WriteLine(Unsafe.Add(ref next, (nint)(-2)));
        Console.WriteLine((int)Unsafe.ByteOffset(ref start, ref next));

        Span<byte> stack = stackalloc byte[3];
        stack[1] = 49;
        ref byte head = ref MemoryMarshal.GetReference(stack);
        Console.WriteLine(Unsafe.AreSame(ref Unsafe.Add(ref head, (nint)1), ref stack[1]));
        Unsafe.Add(ref head, (nuint)1) = 78;
        Console.WriteLine(stack[1]);
    }

    // These selectors are invoked only in Wind, where the backing regions are modeled and bounded.
    public static void EndByteStoreDefense()
    {
        var view = MemoryMarshal.Cast<int, byte>(new[] { 1, 2 }.AsSpan());
        MemoryMarshal.GetReference(view.Slice(view.Length)) = 4;
    }

    public static void ExpiredStackReadDefense()
    {
        Span<int> escaped = EscapeStack();
        Console.WriteLine(MemoryMarshal.GetReference(escaped));
    }

    private static unsafe Span<int> EscapeStack()
    {
        int* memory = stackalloc int[1];
        *memory = 9;
        return new Span<int>(memory, 1);
    }

    public static void ImmutableStringStoreDefense()
    {
        var text = "unchanged".AsSpan();
        var bytes = MemoryMarshal.Cast<char, byte>(text);
        MemoryMarshal.GetReference(bytes) = 4;
    }

    public static void CovariantStoreDefense()
    {
        var rows = new[] { new SpecializedEntry { Score = 13 } };
        var view = new ReadOnlySpan<Entry>(rows);
        MemoryMarshal.GetReference(view) = new Entry();
    }

    public static unsafe void ReferencePointerDefense()
    {
        object[] rows = [new object()];
        ref object first = ref MemoryMarshal.GetReference(rows.AsSpan());
        Console.WriteLine(Unsafe.AsPointer(ref first) == null);
    }

    public static void SubtractRegionDefense()
    {
        var values = new[] { 1, 2, 3 };
        var tail = MemoryMarshal.Cast<int, byte>(values.AsSpan(1));
        Unsafe.Subtract(ref MemoryMarshal.GetReference(tail), 1) = 47;
    }

    public static void BitCastWidthDefense()
    {
        var bytes = new byte[8];
        var wide = BitCast<byte, char>(bytes.AsSpan(2, 1));
        Console.WriteLine(wide.Length);
    }

    public static void BitCastReadonlyDefense()
    {
        var text = "score".AsSpan();
        var bytes = Unsafe.BitCast<ReadOnlySpan<char>, ReadOnlySpan<byte>>(text);
        MemoryMarshal.GetReference(bytes) = 0;
    }

    public static void AddRvaStoreDefense()
    {
        ref ulong start = ref MemoryMarshal.GetReference(Thresholds);
        Unsafe.Add(ref start, (nint)1) = 2;
    }
}
