using System;

public static class ArraySegments
{
    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(SegmentViews): SegmentViews(); break;
            case nameof(SegmentDefaults): SegmentDefaults(); break;
            case nameof(SegmentCovariance): SegmentCovariance(); break;
            case nameof(SegmentCopyAndEnumeration): SegmentCopyAndEnumeration(); break;
            case nameof(SegmentBounds): SegmentBounds(); break;
            default: throw new ArgumentException(nameof(args));
        }
    }

    public static void SegmentViews()
    {
        int[] values = [10, 20, 30, 40, 50];
        ArraySegment<int> whole = values;
        ArraySegment<int> main = new(values, 1, 3);
        Require(ReferenceEquals(main.Array, values) && main.Offset == 1 && main.Count == 3 && whole.Count == 5);

        ArraySegment<int> tail = main.Slice(1);
        Memory<int> writable = main;
        ReadOnlyMemory<int> readOnly = tail;
        main.AsMemory(1)[..1].Span[0] = 31;
        tail.AsMemory(1, 1).Span[0] = 41;
        whole.AsMemory().Span[0] = 11;
        main.AsSpan(^1)[0] = 42;
        main.AsSpan(1..^1)[0] = 32;
        main.AsSpan(0, 1)[0] = 21;
        Require(tail.Count == 2 && tail.Offset == 2 && tail[0] == 32 && tail[1] == 42);
        Require(writable.Span[0] == 21 && readOnly.Span[0] == 32 && values[0] == 11 && values[3] == 42);

        Require(main != whole && main == new ArraySegment<int>(values, 1, 3));
        Require(main.Equals((object)whole.Slice(1, 3)) && main.GetHashCode() == whole.Slice(1, 3).GetHashCode());
        Require(!main.Equals(new ArraySegment<int>([21, 32, 42])));
        Console.WriteLine("pass:SegmentViews");
    }

    public static void SegmentDefaults()
    {
        ArraySegment<int> absent = default;
        ArraySegment<int> implicitNull = (int[])null!;
        ArraySegment<int> empty = ArraySegment<int>.Empty;
        Require(absent.Array == null && absent.Count == 0 && absent.Offset == 0 && absent == implicitNull);
        Require(empty.Array != null && empty.Count == 0 && empty != absent && empty == ArraySegment<int>.Empty);
        Require(empty != new ArraySegment<int>(Array.Empty<int>()));
        Memory<int> blank = absent;
        ReadOnlyMemory<int> readOnly = absent;
        Require(blank.IsEmpty && readOnly.IsEmpty && absent.AsMemory().IsEmpty && absent.AsMemory(0, 0).IsEmpty);
        Require(absent.AsSpan(..).IsEmpty && empty.Slice(0).ToArray().Length == 0);
        Expect<InvalidOperationException>(static () => _ = default(ArraySegment<int>).Slice(0));
        Expect<InvalidOperationException>(static () => _ = default(ArraySegment<int>).ToArray());
        Expect<InvalidOperationException>(static () => _ = default(ArraySegment<int>).GetEnumerator());
        Console.WriteLine("pass:SegmentDefaults");
    }

    public static void SegmentCovariance()
    {
        string[] words = ["zero", "one", "two"];
        object[] covariant = words;
        ArraySegment<object> segment = new(covariant, 1, 2);
        ReadOnlyMemory<object> memory = segment;
        segment[0] = "ONE";
        Require(ReferenceEquals(segment.Array, words) && (string)memory.Span[0] == "ONE" && words[1] == "ONE");
        Expect<ArrayTypeMismatchException>(() => segment[0] = new object());
        Expect<ArrayTypeMismatchException>(() => _ = segment.AsMemory());
        Expect<ArrayTypeMismatchException>(() => _ = segment.AsSpan());
        Expect<ArrayTypeMismatchException>(() => { Memory<object> _ = segment; });
        Require(Expect<ArgumentOutOfRangeException>(() => _ = segment.AsMemory(3)).ParamName == "start");
        Console.WriteLine("pass:SegmentCovariance");
    }

    public static void SegmentCopyAndEnumeration()
    {
        Payload[] items = [new(1), new(2), new(3), new(4)];
        ArraySegment<Payload> source = new(items, 0, 3);
        var snapshot = source.ToArray();
        source.CopyTo(new ArraySegment<Payload>(items, 1, 3));
        items[0].Count = 10;
        var destination = new Payload[4];
        source.CopyTo(destination, 1);
        Require(snapshot[0].Count == 1 && items[1].Count == 1 && items[2].Count == 2 && items[3].Count == 3);
        Require(destination[1].Count == 10 && destination[2].Count == 1 && destination[3].Count == 2);

        var enumerator = source.GetEnumerator();
        Require(enumerator.MoveNext() && enumerator.Current.Count == 10);
        var copiedEnumerator = enumerator;
        Require(enumerator.MoveNext() && copiedEnumerator.Current.Count == 10);
        int sum = 0;
        foreach (var item in source)
        {
            sum += item.Count;
        }
        Require(sum == 13);
        Console.WriteLine("pass:SegmentCopyAndEnumeration");
    }

    public static void SegmentBounds()
    {
        int[] data = [1, 2, 3];
        ArraySegment<int> segment = new(data, 1, 2);
        Require(Expect<ArgumentNullException>(static () => _ = new ArraySegment<int>(null!)).ParamName == "array", "null construction");
        Require(Expect<ArgumentOutOfRangeException>(() => _ = new ArraySegment<int>(data, -1, 0)).ParamName == "offset", "negative construction offset");
        Require(Expect<ArgumentOutOfRangeException>(() => _ = new ArraySegment<int>(data, 0, -1)).ParamName == "count", "negative construction count");
        Require(Expect<ArgumentException>(() => _ = new ArraySegment<int>(data, 2, 2)).ParamName == null, "construction out of bounds");
        Require(Expect<ArgumentOutOfRangeException>(() => _ = segment[2]).ParamName == "index", "index out of bounds");
        Require(Expect<ArgumentOutOfRangeException>(() => _ = segment.Slice(0, 3)).ParamName == "index", "slice out of bounds");
        Require(Expect<ArgumentOutOfRangeException>(() => _ = segment.AsMemory(0, 3)).ParamName == "length", "AsMemory out of bounds");
        Require(Expect<ArgumentOutOfRangeException>(() => _ = segment.AsSpan(^3)).ParamName == "start", "AsSpan out of bounds");
        Require(Expect<ArgumentException>(() => segment.CopyTo(new int[1])).ParamName == "destinationArray", "short copy destination");
        Console.WriteLine("pass:SegmentBounds");
    }

    private static void Require(bool passed, string description = "array segment contract")
    {
        if (!passed)
        {
            throw new InvalidOperationException(description);
        }
    }

    private static T Expect<T>(Action action) where T : Exception
    {
        try
        {
            action();
        }
        catch (T error)
        {
            return error;
        }
        throw new InvalidOperationException("Expected an array segment exception.");
    }

    private struct Payload(int count)
    {
        public int Count = count;
    }
}
