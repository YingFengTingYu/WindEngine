#nullable enable

public static partial class ValidatedCases
{
    private static string?[] Labels() => ["hidden", "coin", null, "lap\0two", "tail"];
    private static object?[] Items() => ["hidden", new Label(), null, 42, "tail"];
    private sealed class Label
    {
        public override string ToString() => "lap";
    }

    public static void JoinCharStringArray() => WriteJoin(string.Join('|', Labels()));
    public static void JoinStringStringArray() => WriteJoin(string.Join(null, Labels()));
    public static void JoinCharObjectArray() => WriteJoin(string.Join('|', Items()));
    public static void JoinStringObjectArray() => WriteJoin(string.Join(" / ", Items()));
    public static void JoinCharStringSpan() => WriteJoin(string.Join('|', new ReadOnlySpan<string?>(Labels(), 1, 3)));
    public static void JoinStringStringSpan() => WriteJoin(string.Join(" / ", new ReadOnlySpan<string?>(Labels(), 1, 3)));
    public static void JoinCharObjectSpan() => WriteJoin(string.Join('|', new ReadOnlySpan<object?>(Items(), 1, 3)));
    public static void JoinStringObjectSpan() => WriteJoin(string.Join(" / ", new ReadOnlySpan<object?>(Items(), 1, 3)));
    public static void JoinCharRange() => WriteJoin(string.Join('|', Labels(), 1, 3));
    public static void JoinStringRange() => WriteJoin(string.Join(" / ", Labels(), 1, 3));
    public static void JoinStringEnumerable() => WriteJoin(string.Join(" / ", (IEnumerable<string?>)Labels()));
    public static void JoinCharGeneric() => WriteJoin(string.Join('|', new List<int> { 7, 7, 42, 7 }));
    public static void JoinStringGeneric() => WriteJoin(string.Join(",", new List<int> { 7, 7, 42, 7 }));

    public static void JoinArguments()
    {
        CheckJoinArgument(() => string.Join('|', (string?[])null!));
        CheckJoinArgument(() => string.Join((string?)null, (object?[])null!));
        CheckJoinArgument(() => string.Join('/', (string?[])null!, -1, -1));
        CheckJoinArgument(() => string.Join('/', Labels(), -1, -1));
        CheckJoinArgument(() => string.Join(" / ", Labels(), 0, -1));
        CheckJoinArgument(() => string.Join(" / ", Labels(), 1, int.MaxValue));
        CheckJoinArgument(() => string.Join(" / ", (IEnumerable<string?>)null!));
        CheckJoinArgument(() => string.Join<int>('/', null!));
    }

    public static void JoinEmptyAndSingleton()
    {
        WriteJoin(string.Join(" / ", Labels(), 5, 0));
        WriteJoin(string.Join('/', default(ReadOnlySpan<object?>)));
        WriteJoin(string.Join(" / ", new object?[] { null }));
        var item = Labels()[1]!;
        Console.WriteLine(ReferenceEquals(item, string.Join('/', new string[] { item })));
        Console.WriteLine(ReferenceEquals(item, string.Join(" / ", YieldLabel(item))));
        Console.WriteLine(ReferenceEquals(item, string.Join<string>('/', YieldLabel(item))));
    }

    private static IEnumerable<string> YieldLabel(string item)
    {
        try { yield return item; }
        finally { Console.WriteLine("disposed"); }
    }

    public static void JoinMutatingItem()
    {
        object?[] items = [null, "before"];
        items[0] = new ReplaceNext(items);
        WriteJoin(string.Join('/', items));
        items[1] = "reset";
        WriteJoin(string.Join(" / ", new ReadOnlySpan<object?>(items)));
        try { WriteJoin(string.Join(" / ", new object[] { new Label(), new BrokenLabel() })); }
        catch (FormatException error) { Console.WriteLine(error.Message); }
    }

    private sealed class ReplaceNext(object?[] items)
    {
        public override string? ToString()
        {
            items[1] = "after";
            return null;
        }
    }

    private sealed class BrokenLabel
    {
        public override string ToString() => throw new FormatException("bad label");
    }

    public static void JoinFormattable()
    {
        var score = new LapLabel();
        WriteJoin(string.Join<LapLabel>('/', new[] { score }));
        WriteJoin(string.Join<LapLabel>('/', new[] { score, score }));
        WriteJoin(string.Join<object>('/', new object[] { score, score }));
        var many = new LapLabel[300];
        Console.WriteLine(string.Join("", many) == new string('L', many.Length));
    }

    public static void JoinMixedValues()
    {
        WriteJoin(string.Join("|", new object?[] { new DateTime(2026, 3, 1), TimeSpan.FromMinutes(3), typeof(Label), ScoreKind.Lap, new int[2] }));
        WriteJoin(string.Join<int?>("/", new int?[] { null, 43, null }));
        WriteJoin(string.Join<ScoreKind>("/", new[] { ScoreKind.Coin, ScoreKind.Lap }));
        WriteJoin(string.Join("|", new object[] { new GenericLabel<int>(), new List<string>(), new Label[1] }));
    }

    private enum ScoreKind { Coin, Lap }
    private sealed class GenericLabel<T>;

    public static void ConcatStrings()
    {
        string a = Labels()[1]!;
        string? b = null;
        WriteJoin(string.Concat(a, b));
        WriteJoin(string.Concat(a, b, a));
        WriteJoin(string.Concat(b, a, a, b));
        Console.WriteLine(ReferenceEquals(string.Concat(a, b, b, b), a));
    }

    public static void ConcatObjects()
    {
        object label = new Label();
        WriteJoin(string.Concat(label));
        WriteJoin(string.Concat(label, null));
        WriteJoin(string.Concat(label, 13, label));
        WriteJoin(string.Concat((object?)null));
    }

    public static void ConcatArrays()
    {
        WriteJoin(string.Concat(Labels()));
        WriteJoin(string.Concat(Items()));
        CheckJoinArgument(() => string.Concat((string[])null!));
        CheckJoinArgument(() => string.Concat((object[])null!));
    }

    public static void ConcatSpans()
    {
        WriteJoin(string.Concat(new ReadOnlySpan<string?>(Labels(), 1, 3)));
        WriteJoin(string.Concat(new ReadOnlySpan<object?>(Items(), 1, 3)));
    }

    public static void ConcatCharacters()
    {
        var a = "score=7".AsSpan(0, 5);
        var b = new ReadOnlySpan<char>(new char[] { '=', '7', '\0' });
        WriteJoin(string.Concat(a, b));
        WriteJoin(string.Concat(b, default, a));
        WriteJoin(string.Concat(a, default, b, a));
    }

    public static void ConcatEnumerables()
    {
        WriteJoin(string.Concat(YieldLabel("lap")));
        WriteJoin(string.Concat<LapLabel>(new LapLabel[3]));
        WriteJoin(string.Concat<int>(new[] { 1, 2, 3 }));
        CheckJoinArgument(() => string.Concat((IEnumerable<string>)null!));
    }

    private readonly struct LapLabel : ISpanFormattable
    {
        public override string ToString() => "plain";
        public string ToString(string? format, IFormatProvider? provider) => "formatted";
        public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
        {
            charsWritten = 0;
            if (destination.Length < 1) return false;
            destination[0] = provider != null && format.IsEmpty ? 'L' : '?';
            charsWritten = 1;
            return true;
        }
    }

    private static void CheckJoinArgument(Func<string> call)
    {
        try { WriteJoin(call()); }
        catch (ArgumentException error) { Console.WriteLine(error.GetType().Name + " " + error.ParamName); }
    }

    private static void WriteJoin(string value) => Console.WriteLine("[" + value.Replace('\0', '~') + "]");
}
