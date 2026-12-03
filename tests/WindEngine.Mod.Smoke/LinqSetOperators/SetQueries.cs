public static class SetQueries
{
    public static void Main(string[] args) => typeof(SetQueries).GetMethod(args[0])!.Invoke(null, null);

    public static void OrderAndDuplicates()
    {
        int[] first = [3, 1, 3, 2, 4], second = [4, 1, 4, 5];
        Console.WriteLine(string.Join(",", first.Union(second)));
        Console.WriteLine(string.Join(",", first.Intersect(second)));
        Console.WriteLine(string.Join(",", first.Except(second)));
        string?[] names = ["A", null, "a", "B"], other = [null, "b", "C"];
        Console.WriteLine(string.Join("/", names.Union(other, StringComparer.OrdinalIgnoreCase)));
        Console.WriteLine(string.Join("/", names.Intersect(other, StringComparer.OrdinalIgnoreCase)));
        Console.WriteLine(string.Join("/", names.Except(other, StringComparer.OrdinalIgnoreCase)));
    }

    private sealed class LastDigit : IEqualityComparer<int>
    {
        public bool Equals(int x, int y) => x % 10 == y % 10;
        public int GetHashCode(int value) => value % 10;
    }

    public static void ByKey()
    {
        string[] first = ["a", "bb", "cc", "ddd"], second = ["x", "yy", "zzzz"];
        int[] keys = [2, 2, 3];
        Console.WriteLine(string.Join("/", first.UnionBy(second, s => s.Length)));
        Console.WriteLine(string.Join("/", first.IntersectBy(keys, s => s.Length)));
        Console.WriteLine(string.Join("/", first.ExceptBy(keys, s => s.Length)));
        var comparer = new LastDigit();
        int[] left = [12, 22, 15], right = [32, 33];
        Console.WriteLine(string.Join(",", left.UnionBy(right, x => x, comparer)));
        Console.WriteLine(string.Join(",", left.IntersectBy(right, x => x, comparer)));
        Console.WriteLine(string.Join(",", left.ExceptBy(right, x => x, comparer)));
    }

    private static IEnumerable<int> Trace(string name, int[] values)
    {
        Console.WriteLine(name + " start");
        try
        {
            foreach (var value in values)
            {
                Console.WriteLine(name + value);
                yield return value;
            }
        }
        finally { Console.WriteLine(name + " disposed"); }
    }

    public static void DeferredEnumeration()
    {
        int[] values = [2, 4, 5];
        var first = Trace("first", values);
        var second = Trace("second", [2, 6]);
        var union = first.Union(second);
        var intersect = first.Intersect(second);
        var except = first.Except(second);
        Console.WriteLine("queries constructed");
        Console.WriteLine(union.First());
        Console.WriteLine(intersect.First());
        Console.WriteLine(except.First());
        values[0] = 6;
        Console.WriteLine(string.Join(",", intersect));
        try
        {
            _ = first.UnionBy(second, n => n == 4 ? throw new FormatException() : n).ToArray();
        }
        catch (FormatException) { Console.WriteLine("selector failed"); }
    }

    public static void NullArguments()
    {
        IEnumerable<int> empty = Array.Empty<int>();
        Check(() => Enumerable.Union<int>(null!, null!));
        Check(() => empty.Except(null!));
        Check(() => empty.Intersect(null!));
        Check(() => Enumerable.UnionBy<int, int>(null!, null!, null!));
        Check(() => empty.ExceptBy<int, int>(null!, null!));
        Check(() => empty.IntersectBy<int, int>(empty, null!));
        static void Check(Action construct)
        {
            try { construct(); Console.WriteLine("accepted"); }
            catch (ArgumentNullException ex) { Console.WriteLine(ex.ParamName); }
        }
    }

    public static void SetOperand()
    {
        var comparer = new CountingComparer();
        int[] values = [2, 3];
        var keys = new HashSet<int>([1, 2], comparer);
        comparer.Calls = 0;
        Console.WriteLine(string.Join(",", values.Intersect(keys, comparer)));
        Console.WriteLine(comparer.Calls);
        comparer.Calls = 0;
        Console.WriteLine(string.Join(",", values.Except(keys, comparer)));
        Console.WriteLine(comparer.Calls);
        var equivalent = new CountingComparer();
        Console.WriteLine(string.Join(",", values.IntersectBy(keys, x => x, equivalent)));
        Console.WriteLine(equivalent.Calls);
        Console.WriteLine(comparer.Calls);
        Console.WriteLine(string.Join(",", keys));
    }

    private sealed class CountingComparer : IEqualityComparer<int>
    {
        public int Calls;
        public bool Equals(int x, int y) => x == y;
        public int GetHashCode(int value) { Calls++; return value; }
        public override bool Equals(object? obj) => obj is CountingComparer;
        public override int GetHashCode() => 1;
    }

    public static void ChainedUnion()
    {
        var comparer = new CountingComparer();
        var equivalent = new CountingComparer();
        int[] first = [2, 2, 1], second = [3, 1], third = [4, 2];
        var initial = first.Union(second, comparer);
        var combined = initial.Union(third, equivalent);
        Console.WriteLine(string.Join(",", combined));
        Console.WriteLine(comparer.Calls + "/" + equivalent.Calls);
        Console.WriteLine(string.Join(",", initial));
        Console.WriteLine(comparer.Calls + "/" + equivalent.Calls);
    }

    private struct Score { public int Value; }

    public static void ElementCopies()
    {
        Score[] left = [new() { Value = 2 }, new() { Value = 4 }], right = [new() { Value = 3 }];
        int Key(Score score) => ++score.Value;
        var union = left.UnionBy(right, Key).ToArray();
        Console.WriteLine(union[0].Value + "/" + union[2].Value);
        union[0].Value = 7;
        Console.WriteLine(left[0].Value);

        var a = new object();
        object[] shared = [a, new object()];
        var retained = shared.Intersect([a]).Single();
        Console.WriteLine(ReferenceEquals(a, retained));
    }

    public static void SequenceEquality()
    {
        byte[] bytes = [13, 10, 13, 10];
        var queue = new Queue<byte>(bytes);
        Console.WriteLine(queue.SequenceEqual(bytes));
        queue.Enqueue(13);
        Console.WriteLine(queue.SequenceEqual(bytes));
        Console.WriteLine(bytes.SequenceEqual(new byte[] { 10, 13, 10, 13 }));

        string?[] first = ["A", null, "B"], second = ["a", null, "b"];
        Console.WriteLine(first.SequenceEqual(second, StringComparer.OrdinalIgnoreCase));
        Console.WriteLine(first.SequenceEqual(second, null));
        Console.WriteLine(Array.Empty<int>().SequenceEqual(Array.Empty<int>()));

        var left = new[] { new SequenceKey { Value = 4 } };
        var right = new[] { new SequenceKey { Value = 14 } };
        Console.WriteLine(left.SequenceEqual(right));
        Console.WriteLine(left[0].Value);
    }

    public static void SequenceEqualityEnumeration()
    {
        Console.WriteLine(Trace("left", [1, 2, 3]).SequenceEqual(Trace("right", [11, 32, 43]), new LastDigit()));
        Console.WriteLine(Trace("left", [1, 2, 3]).SequenceEqual(Trace("right", [1, 4, 3])));
        try
        {
            _ = Trace("left", [1, 2]).SequenceEqual(Trace("right", [1, 2]), new FailingEquality());
        }
        catch (FormatException) { Console.WriteLine("comparer failed"); }

        Console.WriteLine(new[] { 1 }.SequenceEqual(new[] { 1, 2 }, new FailingEquality()));
        try { _ = Enumerable.SequenceEqual<int>(null!, null!); }
        catch (ArgumentNullException error) { Console.WriteLine(error.ParamName); }
        try { _ = new[] { 1 }.SequenceEqual(null!, new FailingEquality()); }
        catch (ArgumentNullException error) { Console.WriteLine(error.ParamName); }
    }

    private struct SequenceKey : IEquatable<SequenceKey>
    {
        public int Value;

        public bool Equals(SequenceKey other)
        {
            Value %= 10;
            return Value == other.Value % 10;
        }
    }

    private sealed class FailingEquality : IEqualityComparer<int>
    {
        public bool Equals(int left, int right) => throw new FormatException();
        public int GetHashCode(int value) => throw new InvalidOperationException("Sequence comparisons do not hash items.");
    }
}
