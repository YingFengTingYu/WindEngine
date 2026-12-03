using System.Runtime.CompilerServices;

public static partial class MemoryViews
{
    public static void ArrayBackedIntegers()
    {
        int[] values = [11, 20, 30, 44];
        Memory<int> writable = new(values, 1, 2);
        ReadOnlyMemory<int> readOnly = writable.Slice(0, 2).Slice(1, 1);
        writable.Span[1] = 72;
        int[] snapshot = readOnly.ToArray();
        writable.Span[1] = 73;
        Require(writable.Length == 2 && readOnly.Length == 1 && values[2] == 73 && readOnly.Span[0] == 73 && snapshot[0] == 72,
            "nested writable and read-only slices alias, while ToArray copies");
        ReadOnlyMemory<int> readOnlyConstructor = new(values, 2, 2);
        values[2] = 75;
        Require(readOnlyConstructor.Span[0] == 75 && readOnly.Span[0] == 75 && values[1] == 20, "read-only constructor aliases the same array");
        Console.WriteLine("pass:ArrayBackedIntegers");
    }

    public static void ArrayBackedReferences()
    {
        string[] values = ["first", "second", "third"];
        Memory<string> writable = values.AsMemory(1);
        ReadOnlyMemory<string> readOnly = writable.Slice(1);
        writable.Span[1] = "updated";
        string[] snapshot = readOnly.ToArray();
        values[2] = "later";
        Require(writable.Length == 2 && readOnly.Span[0] == "later" && snapshot[0] == "updated", "reference elements alias and copy");

        Node[] nodes = [new(23), new(42)];
        Memory<Node> implicitView = nodes;
        ReadOnlyMemory<Node> implicitReadOnly = nodes;
        Node replacement = new(99);
        implicitView.Span[1] = replacement;
        Require(ReferenceEquals(implicitReadOnly.Span[1], replacement) && ReferenceEquals(nodes[1], replacement),
            "implicit reference array conversions preserve identity");
        Console.WriteLine("pass:ArrayBackedReferences");
    }

    public static void ArrayBackedStructs()
    {
        var values = new Item[3];
        values[1].Inner.Score = 15;
        values[1].Reference = new Node(27);
        Memory<Item> writable = new(values);
        ReadOnlyMemory<Item> readOnly = new ReadOnlyMemory<Item>(values).Slice(1, 1);
        Item[] snapshot = readOnly.ToArray();
        writable.Slice(1).Span[0].Inner.Score = 19;
        Require(values[1].Inner.Score == 19 && readOnly.Span[0].Inner.Score == 19 && snapshot[0].Inner.Score == 15,
            "writing a nested struct field through Span updates its original element");
        Require(ReferenceEquals(snapshot[0].Reference, values[1].Reference) && snapshot[0].Reference!.Number == 27,
            "snapshot preserves reference identity inside copied struct");
        var replacement = new Node(48);
        writable.Span[1].Reference = replacement;
        Require(ReferenceEquals(readOnly.Span[0].Reference, replacement) && !ReferenceEquals(snapshot[0].Reference, replacement),
            "snapshot has independent value storage");
        Console.WriteLine("pass:ArrayBackedStructs");
    }

    public static void CovariantArrays()
    {
        object[] covariant = new string[] { "first", "second", "third" };
        ReadOnlyMemory<object> view = new(covariant, 1, 2);
        ReadOnlyMemory<object> implicitView = covariant;
        covariant[1] = "updated";
        Require((string)view.Span[0] == "updated" && (string)implicitView.Span[2] == "third", "read-only views can use a covariant array");
        object[] snapshot = view.ToArray();
        Require(snapshot.GetType() == typeof(object[]) && (string)snapshot[0] == "updated", "snapshot has the requested element type");
        snapshot[0] = new object();
        Require((string)covariant[1] == "updated", "writing a snapshot cannot affect the covariant array");
        Expect<ArrayTypeMismatchException>(() => _ = new Memory<object>(covariant), "writable constructor accepts wrong array type");
        Expect<ArrayTypeMismatchException>(() => _ = new Memory<object>(covariant, 0, 0), "empty writable constructor accepts wrong array type");
        Expect<ArrayTypeMismatchException>(() => _ = covariant.AsMemory(), "writable AsMemory accepts wrong array type");
        Expect<ArrayTypeMismatchException>(() => _ = covariant.AsMemory(int.MaxValue), "writable AsMemory(int) must validate covariance first");
        Expect<ArrayTypeMismatchException>(() => _ = covariant.AsMemory(^10), "writable AsMemory(Index) must validate covariance first");
        Expect<ArgumentOutOfRangeException>(() => _ = covariant.AsMemory(3..1), "writable AsMemory(Range) must validate range first");
        Console.WriteLine("pass:CovariantArrays");
    }

    public static void PrimitiveArrayAliases()
    {
        uint[] raw = [9, uint.MaxValue, 11];
        int[] signed = (int[])(object)raw;
        Memory<int> signedView = new(signed, 1, 1);
        ReadOnlyMemory<int> readOnlySigned = new(signed, 1, 1);
        Require(signedView.Span[0] == -1 && readOnlySigned.ToArray()[0] == -1, "primitive array aliases retain their bits");
        signedView.Span[0] = -2;
        Require(raw[1] == 0xFFFFFFFEu && readOnlySigned.Span[0] == -2, "primitive array aliases write through");
        Console.WriteLine("pass:PrimitiveArrayAliases");
    }

    public static void StringBackedCharacters()
    {
        const string text = "n\u2603rth";
        ReadOnlyMemory<char> chars = text.AsMemory(1, 3);
        Require(chars.Length == 3 && chars.Slice(1).Span[0] == 'r' && chars.Span[0] == '\u2603', "string-backed char span");
        char[] snapshot = chars.ToArray();
        snapshot[0] = 'x';
        Require(chars.Span[0] == '\u2603' && chars.ToString() == "\u2603rt", "char snapshots are independent and string view keeps the slice");
        char[] destination = ['0', '0', '0', '0'];
        chars.CopyTo(destination.AsMemory(1));
        Require(destination[0] == '0' && destination[1] == '\u2603' && destination[3] == 't', "copy from string storage to an array slice");
        Console.WriteLine("pass:StringBackedCharacters");
    }

    public static void MemoryRanges()
    {
        int[] source = [1, 2, 3, 4, 5];
        Memory<int> full = source.AsMemory();
        Memory<int> range = source.AsMemory(1..^1);
        Memory<int> index = source.AsMemory(^2);
        Memory<int> offset = source.AsMemory(2, 1);
        range.Span[2] = 70;
        Require(full.Length == 5 && index.Length == 2 && index.Span[0] == 70 && offset.Span[0] == 3,
            "array Index and Range offsets alias the array");
        Require(range.Length == 3 && range.Span[0] == 2 && full.Span[3] == 70, "range endpoints and mutation");
        const string text = "abcdef";
        Require(text.AsMemory().Length == 6 && text.AsMemory(2).Span[0] == 'c', "full string and integer offset");
        Require(text.AsMemory(^2).Span[0] == 'e' && text.AsMemory(1..^2).Span[2] == 'd', "string Index and Range offsets");
        Require(source.AsMemory(^0).IsEmpty && source.AsMemory(5..5).IsEmpty && text.AsMemory(^0..).IsEmpty, "empty views at end");
        Console.WriteLine("pass:MemoryRanges");
    }

    public static void MemoryDefaults()
    {
        Memory<int> empty = default;
        ReadOnlyMemory<int> readOnly = empty;
        Require(empty.Length == 0 && readOnly.IsEmpty && empty.Span.IsEmpty && readOnly.Span.IsEmpty, "default view and implicit conversion");
        Require(empty.Slice(0).ToArray().Length == 0 && readOnly.Slice(0, 0).ToArray().Length == 0, "default view allows empty slices");
        Require(Memory<int>.Empty.IsEmpty && ReadOnlyMemory<int>.Empty.Length == 0, "static empty views");
        Require(default(Memory<Item>).IsEmpty && default(ReadOnlyMemory<Node>).Span.Length == 0, "default with guest value and reference elements");

        int[]? values = null;
        string? text = null;
        Require(new Memory<int>(values).IsEmpty && new ReadOnlyMemory<int>(values, 0, 0).IsEmpty,
            "null array constructors accept an empty view");
        Memory<int> implicitArray = values;
        ReadOnlyMemory<int> implicitReadOnlyArray = values;
        Require(implicitArray.IsEmpty && implicitReadOnlyArray.IsEmpty && values.AsMemory(0, 0).IsEmpty,
            "implicit conversions and AsMemory accept the null array at zero");
        Require(values.AsMemory(Index.Start).IsEmpty && values.AsMemory(default(Range)).IsEmpty, "null array Index.Start and default Range");
        Require(text.AsMemory().IsEmpty && text.AsMemory(0, 0).IsEmpty && text.AsMemory(Index.Start).IsEmpty && text.AsMemory(default(Range)).IsEmpty,
            "null string defaults and numeric zero");
        Console.WriteLine("pass:MemoryDefaults");
    }

    public static void MemoryBounds()
    {
        int[] data = [7, 8, 9];
        Memory<int> slice = new(data, 1, 2);
        ReadOnlyMemory<int> readOnly = slice;
        Require(Expect<ArgumentOutOfRangeException>(() => _ = new Memory<int>(data, int.MaxValue, 1), "array constructor offset overflow").ParamName == null,
            "array constructor bounds have no parameter name");
        Expect<ArgumentOutOfRangeException>(() => _ = new ReadOnlyMemory<int>(data, 1, -1), "read-only constructor rejects negative length");
        Require(Expect<ArgumentOutOfRangeException>(() => _ = slice.Slice(-1), "negative slice offset").ParamName == "start",
            "slice offset names the start parameter");
        Expect<ArgumentOutOfRangeException>(() => _ = readOnly.Slice(1, int.MaxValue), "read-only slice cannot escape its parent view");
        Expect<IndexOutOfRangeException>(() => _ = readOnly.Span[2], "span cannot read beyond its last element");
        Require(Expect<ArgumentOutOfRangeException>(() => _ = data.AsMemory(2..1), "reversed array range").ParamName == "length",
            "reversed range names the length parameter");
        Require(Expect<ArgumentOutOfRangeException>(static () => _ = "abc".AsMemory(3, 1), "string bounds").ParamName == "start",
            "string bounds name the start parameter");

        Expect<ArgumentOutOfRangeException>(static () => _ = new Memory<int>(null, 1, 0), "null array constructor only permits zero bounds");
        Expect<ArgumentOutOfRangeException>(static () => _ = ((int[]?)null).AsMemory(0, 1), "null array integer bounds");
        Require(Expect<ArgumentNullException>(static () => _ = ((int[]?)null).AsMemory(Index.End), "null array from-end index").ParamName == "array",
            "null array Index names the array parameter");
        Require(Expect<ArgumentNullException>(static () => _ = ((string?)null).AsMemory(..), "null string full range").ParamName == "text",
            "null string Range names the text parameter");
        Console.WriteLine("pass:MemoryBounds");
    }

    public static void MemoryCopy()
    {
        int[] values = [1, 2, 3, 4, 5];
        Memory<int> all = values;
        all.Slice(0, 4).CopyTo(all.Slice(1));
        Require(values[0] == 1 && values[1] == 1 && values[4] == 4, "overlap copies to an offset on the right");
        ReadOnlyMemory<int> readOnly = all.Slice(2);
        Require(readOnly.TryCopyTo(all.Slice(0, 3)), "read-only overlap copy succeeds");
        Require(values[0] == 2 && values[1] == 3 && values[2] == 4 && values[3] == 3 && values[4] == 4, "overlap copies to an offset on the left");
        Require(!readOnly.TryCopyTo(all.Slice(0, 2)) && values[0] == 2, "short destination remains unchanged");
        Expect<ArgumentException>(() => all.CopyTo(all.Slice(3)), "copy into a short destination must throw");
        Console.WriteLine("pass:MemoryCopy");
    }

    public static void MemoryEquality()
    {
        int[] storage = [10, 20, 20];
        Memory<int> left = storage.AsMemory(1, 1);
        Memory<int> same = new(storage, 1, 1);
        ReadOnlyMemory<int> readOnly = left;
        Require(left.Equals(same) && left.GetHashCode() == same.GetHashCode(), "equal mutable views share owner and coordinates");
        Require(!left.Equals(storage.AsMemory(2, 1)) && !left.Equals(new int[] { 20 }.AsMemory()), "equal contents alone are insufficient");
        Require(left.Equals((object)readOnly) && readOnly.Equals((object)left) && readOnly.GetHashCode() == left.GetHashCode(),
            "boxing and implicit conversion preserve memory identity");
        Require(!readOnly.Equals((object)default(ReadOnlyMemory<byte>)) && !left.Equals(null), "unrelated objects are not equal");
        Console.WriteLine("pass:MemoryEquality");
    }

    public static void MemoryAfterCollection()
    {
        ReadOnlyMemory<Item> view = CreateDetachedMemory();
        GC.Collect();
        Require(view.Span[0].Reference!.Number == 63 && view.Span[0].Inner.Score == 72, "memory keeps array and nested references alive");
        Console.WriteLine("pass:MemoryAfterCollection");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ReadOnlyMemory<Item> CreateDetachedMemory()
    {
        var values = new Item[3];
        values[1].Reference = new Node(63);
        values[1].Inner.Score = 72;
        return new ReadOnlyMemory<Item>(values, 1, 1);
    }

    public static void MemoryAfterAwait()
    {
        int[] source = [11, 29, 31, 47];
        ReadOnlyMemory<int> result = RetainMemory(source.AsMemory(1, 2)).GetAwaiter().GetResult();
        Require(source[1] == 29 && source[2] == 71 && result.Span[0] == 71, "mutation after resumption reaches the original array");
        source[2] = 73;
        Require(result.Length == 1 && result.Span[0] == 73, "memory returned by task still aliases the array");
        Console.WriteLine("pass:MemoryAfterAwait");
    }

    private static async Task<ReadOnlyMemory<int>> RetainMemory(Memory<int> memory)
    {
        ReadOnlyMemory<int> readOnly = memory.Slice(1);
        await Task.Yield();
        memory.Span[1] = 71;
        Require(readOnly.Span[0] == 71, "read-only copy retained across suspension");
        return readOnly;
    }

    private sealed class Node(int number)
    {
        public readonly int Number = number;
    }

    private struct Item
    {
        public InnerItem Inner;
        public Node? Reference;
    }

    private struct InnerItem
    {
        public int Score;
    }
}
