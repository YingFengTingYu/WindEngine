public static partial class ValidatedCases
{
    private struct PrizeSlot(int score, object? token) : IEquatable<PrizeSlot>
    {
        internal int Score = score;
        internal object? Token = token;

        public bool Equals(PrizeSlot other) => Score == other.Score && ReferenceEquals(Token, other.Token);
    }

    public static void SpanFillAndCopy()
    {
        Span<int> values = stackalloc int[4];
        values.Fill(7);
        values.Slice(1, 2).Fill(42);
        int[] copy = values.ToArray();
        values[2] = 99;
        Console.WriteLine($"span={values[0]}/{values[1]}/{values[2]}/{values[3]},copy={copy[0]}/{copy[1]}/{copy[2]}/{copy[3]}");
    }

    public static void SpanGuestValueCopies()
    {
        object token = 123;
        var item = new PrizeSlot(7, token);
        var prizes = new PrizeSlot[4];
        Span<PrizeSlot> slice = new(prizes, 1, 2);
        slice.Fill(item);
        item.Score = 42;
        PrizeSlot[] copy = slice.ToArray();
        slice[0].Score = 13;
        copy[1].Score = 19;
        Console.WriteLine($"storage={prizes[0].Score}/{prizes[1].Score}/{prizes[2].Score}/{prizes[3].Score},copy={copy[0].Score}/{copy[1].Score}");
        Console.WriteLine($"token={ReferenceEquals(token, prizes[1].Token)}/{ReferenceEquals(token, copy[1].Token)}/{(int)copy[0].Token!}");
    }

    public static void SpanEmptyAndCovariant()
    {
        Span<int> empty = default;
        empty.Fill(42);
        int[] backing = [7];
        Span<int> slice = new(backing, 1, 0);
        slice.Fill(99);
        ReadOnlySpan<int> emptyReadOnly = slice;
        int[] shared = Array.Empty<int>();
        Console.WriteLine($"empty={ReferenceEquals(empty.ToArray(), shared)}/{ReferenceEquals(slice.ToArray(), shared)}/{ReferenceEquals(emptyReadOnly.ToArray(), shared)}/{backing[0]}");

        object[] covariant = new string[] { "lap" };
        try
        {
            Span<object> writable = new(covariant);
            writable.Fill(42);
            Console.WriteLine("covariant-write=returned");
        }
        catch (ArrayTypeMismatchException)
        {
            Console.WriteLine("covariant-write=ArrayTypeMismatchException");
        }

        ReadOnlySpan<object> readable = new(covariant);
        object[] copy = readable.ToArray();
        copy[0] = 42;
        Console.WriteLine($"covariant-copy={copy.GetType() == typeof(object[])}/{covariant[0]}/{(int)copy[0]}");
    }

    public static void ArrayGenericInterfaceValues()
    {
        object token = new();
        PrizeSlot[] backing = [new(7, token), new(9, null)];
        IList<PrizeSlot> values = backing;
        var original = backing[0];
        object boxed = values[0];
        var copy = values[0];
        copy.Score++;
        values[1] = copy;
        copy.Score++;
        Console.WriteLine($"values={values.Count}/{values.IsReadOnly}/{values.Contains(original)}/{values.IndexOf(copy)}/{values[1].Score}");
        Console.WriteLine($"boxing={((PrizeSlot)boxed).Score}/{ReferenceEquals(((PrizeSlot)boxed).Token, token)}");
        ReportFailure("add", () => values.Add(copy));
        ReportFailure("negative", () => _ = values[-1]);
        ReportFailure("end", () => values[values.Count] = copy);
    }

    public static void ArrayGenericInterfaceCovariant()
    {
        string?[] backing = ["lap", null];
        IList<object?> values = backing;
        values[1] = "finish";
        Console.WriteLine($"values={values.Count}/{values.Contains("finish")}/{values.Contains(42)}/{backing[1]}");
        ReportFailure("wrong-type", () => values[1] = 42);
        ReportFailure("bounds-before-type", () => values[values.Count] = 42);
        Console.WriteLine($"after={values[1]}/{backing[1]}");
    }

    public static void ListFromSpan()
    {
        Span<int> values = stackalloc int[2];
        values.Fill(7);
        values[1] = 42;
        var list = new List<int>(values.ToArray());
        values[1] = 99;
        Console.WriteLine($"list={list[0]}/{list[1]}/{values[1]}");
        ReportFailure("end", () => _ = list[list.Count]);
        System.Collections.ICollection legacy = list;
        int before = legacy.Count;
        list.Add(7);
        Console.WriteLine($"legacy-count={before}/{legacy.Count}");
    }

    public static void DictionaryIndexer()
    {
        var map = new Dictionary<string, int> { ["lap"] = 7 };
        map["lap"] = 42;
        map["bonus"] = 9;
        IDictionary<string, int> writable = map;
        IReadOnlyDictionary<string, int> readable = map;
        writable["bonus"]++;
        Console.WriteLine($"scores={map["lap"]}/{writable["bonus"]}/{readable["bonus"]}");
        ReportFailure("missing", () => _ = map["unknown"]);
        ReportFailure("null-key-read", () => _ = map[null!]);
        ReportFailure("null-key-write", () => map[null!] = 42);
        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["lap"] = null!, ["bonus"] = "First" };
        Console.WriteLine($"contains={map.ContainsValue(42)}/{map.ContainsValue(7)}/{labels.ContainsValue(null!)}/{labels.ContainsValue("first")}");
    }

    public static void DictionaryGuestValueCopies()
    {
        object token = 42;
        var item = new PrizeSlot(7, token);
        var map = new Dictionary<string, PrizeSlot> { ["lap"] = item };
        item.Score++;
        var copy = map["lap"];
        copy.Score++;
        Console.WriteLine($"value={map["lap"].Score}/{item.Score}/{copy.Score}/{ReferenceEquals(token, map["lap"].Token)}/{(int)copy.Token!}");
        Console.WriteLine($"contains={map.ContainsValue(new PrizeSlot(7, token))}/{map.ContainsValue(copy)}");
    }
}
