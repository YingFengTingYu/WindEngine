using System.Collections;
using System.Runtime.CompilerServices;
using EmptyTail = System.ValueTuple<int, int, int, int, int, int, int, System.ValueTuple>;
using InvalidTail = System.ValueTuple<int, int, int, int, int, int, int, int>;

public static class ValueTupleContracts
{
    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(EqualityAndOrdering): EqualityAndOrdering(); break;
            case nameof(ComparisonErrors): ComparisonErrors(); break;
            case nameof(GuestTypedCallbacks): GuestTypedCallbacks(); break;
            case nameof(StructuralEquality): StructuralEquality(); break;
            case nameof(StructuralOrdering): StructuralOrdering(); break;
            case nameof(StructuralHash): StructuralHash(); break;
            case nameof(DefaultHash): DefaultHash(); break;
            case nameof(TupleIndex): TupleIndex(); break;
            case nameof(IndexCopies): IndexCopies(); break;
            case nameof(TupleFormatting): TupleFormatting(); break;
            case nameof(GuestFormatting): GuestFormatting(); break;
            case nameof(InvalidRestConstruction): InvalidRestConstruction(); break;
            case nameof(InvalidRestShape): InvalidRestShape(); break;
            case nameof(EmptyRestShape): EmptyRestShape(); break;
            case nameof(RestOperations): RestOperations(); break;
            case nameof(Factories): Factories(); break;
            case nameof(NestedStructuralComparisons): NestedStructuralComparisons(); break;
            default: throw new ArgumentException(args[0]);
        }
    }

    public static void EqualityAndOrdering()
    {
        Compare("zero", default(ValueTuple), default(ValueTuple));
        Compare("one", new ValueTuple<int>(1), new ValueTuple<int>(9));
        Compare("seven", (1, 2, 3, 4, 5, 6, 7), (1, 2, 3, 4, 5, 6, 9));
        Compare("eight", (1, 2, 3, 4, 5, 6, 7, 8), (1, 2, 3, 4, 5, 6, 7, 9));
        Compare("nine", (1, 2, 3, 4, 5, 6, 7, 8, 9), (1, 2, 3, 4, 5, 6, 7, 8, 0));
        Compare("sixteen", (1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16),
            (1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 17));
    }

    private static void Compare<T>(string label, T left, T right) where T : struct, IEquatable<T>, IComparable<T>
    {
        Console.WriteLine(label + ":typed");
        Console.WriteLine(left.Equals(left));
        Console.WriteLine(left.Equals(right));
        Console.WriteLine(left.CompareTo(right));
        Console.WriteLine(right.CompareTo(left));
        object boxed = left;
        Console.WriteLine(label + ":boxed");
        Console.WriteLine(boxed.Equals(left));
        Console.WriteLine(boxed.Equals(right));
        Console.WriteLine(((IComparable)boxed).CompareTo(right));
    }

    public static void ComparisonErrors()
    {
        CheckComparisonErrors("zero", default(ValueTuple));
        CheckComparisonErrors("one", new ValueTuple<int>(1));
        CheckComparisonErrors("eight", (1, 2, 3, 4, 5, 6, 7, 8));
    }

    private static void CheckComparisonErrors(string label, object tuple)
    {
        Console.WriteLine(label);
        object wrong = new ValueTuple<long>(1);
        var comparable = (IComparable)tuple;
        Console.WriteLine(tuple.Equals(wrong));
        Console.WriteLine(tuple.Equals(null));
        Console.WriteLine(comparable.CompareTo(null));
        Try("incompatible comparison", () => _ = comparable.CompareTo(wrong));
        Console.WriteLine(((IStructuralEquatable)tuple).Equals(wrong, null!));
        Console.WriteLine(((IStructuralEquatable)tuple).Equals(null, null!));
        Console.WriteLine(((IStructuralComparable)tuple).CompareTo(null, null!));
        Try("incompatible structural comparison", () => _ = ((IStructuralComparable)tuple).CompareTo(wrong, null!));
        Try("null equality comparer", () => Console.WriteLine(((IStructuralEquatable)tuple).Equals(tuple, null!)));
        Try("null ordering comparer", () => Console.WriteLine(((IStructuralComparable)tuple).CompareTo(tuple, null!)));
        Try("null hash comparer", () => Console.WriteLine(((IStructuralEquatable)tuple).GetHashCode(null!)));
    }

    public static void GuestTypedCallbacks()
    {
        var left = (new Key(1), new Key(2));
        var right = (new Key(11), new Key(3));
        Console.WriteLine(left.Equals(right));
        Console.WriteLine(left.CompareTo(right));
        Console.WriteLine(left.Equals((new Key(4), new Key(2))));
        Console.WriteLine(left.CompareTo((new Key(4), new Key(2))));
        Console.WriteLine(left.GetHashCode() == HashCode.Combine(1, 2));
        var longTuple = (new Key(1), 2, 3, 4, 5, 6, 7, new Key(8), new Key(9));
        Console.WriteLine(longTuple.GetHashCode() == HashCode.Combine(2, 3, 4, 5, 6, 7, HashCode.Combine(8, 9)));
    }

    public static void StructuralEquality()
    {
        CheckEquality("zero", default(ValueTuple), default(ValueTuple));
        CheckEquality("one-null", new ValueTuple<string?>(null), new ValueTuple<string?>("x"));
        CheckEquality("seven-early", (1, 2, 3, 4, 5, 6, 7), (11, 9, 3, 4, 5, 6, 7));
        CheckEquality("eight", (1, 2, 3, 4, 5, 6, 7, 8), (11, 12, 13, 14, 15, 16, 17, 8));
        CheckEquality("nine", (1, 2, 3, 4, 5, 6, 7, 8, 9), (11, 12, 13, 14, 15, 16, 17, 8, 0));
        CheckEquality("sixteen", (1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16),
            (11, 12, 13, 14, 15, 16, 17, 8, 9, 10, 11, 12, 13, 14, 15, 16));
    }

    private static void CheckEquality(string label, IStructuralEquatable left, object right)
    {
        Console.WriteLine(label);
        Console.WriteLine(left.Equals(right, new RecordingComparer()));
    }

    public static void StructuralOrdering()
    {
        CheckOrdering("zero", default(ValueTuple), default(ValueTuple));
        CheckOrdering("one-null", new ValueTuple<string?>(null), new ValueTuple<string?>("x"));
        CheckOrdering("seven-early", (1, 2, 3, 4, 5, 6, 7), (1, 5, 3, 4, 5, 6, 7));
        CheckOrdering("eight", (1, 2, 3, 4, 5, 6, 7, 8), (1, 2, 3, 4, 5, 6, 7, 0));
        CheckOrdering("nine", (1, 2, 3, 4, 5, 6, 7, 8, 9), (1, 2, 3, 4, 5, 6, 7, 8, 0));
        CheckOrdering("sixteen", (1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16),
            (1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 17));
    }

    private static void CheckOrdering(string label, IStructuralComparable left, object right)
    {
        Console.WriteLine(label);
        Console.WriteLine(left.CompareTo(right, new RecordingComparer()));
    }

    public static void StructuralHash()
    {
        CheckHash("zero", default(ValueTuple), 0);
        CheckHash("one-null", new ValueTuple<string?>(null), 57);
        CheckHash("seven", (1, 2, 3, 4, 5, 6, 7), HashCode.Combine(13, 26, 39, 52, 65, 78, 91));
        CheckHash("eight", (1, 2, 3, 4, 5, 6, 7, 8), HashCode.Combine(13, 26, 39, 52, 65, 78, 91, 104));
        CheckHash("nine", (1, 2, 3, 4, 5, 6, 7, 8, 9),
            HashCode.Combine(26, 39, 52, 65, 78, 91, HashCode.Combine(104, 117)));
        CheckHash("sixteen", (1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16),
            HashCode.Combine(117, 130, 143, 156, 169, 182, HashCode.Combine(195, 208)));
    }

    private static void CheckHash(string label, IStructuralEquatable tuple, int expected)
    {
        Console.WriteLine(label);
        Console.WriteLine(tuple.GetHashCode(new RecordingComparer()) == expected);
    }

    public static void DefaultHash()
    {
        Console.WriteLine(default(ValueTuple).GetHashCode() == 0);
        Console.WriteLine(new ValueTuple<string?>(null).GetHashCode() == 0);
        Console.WriteLine((1, 2, 3, 4, 5, 6, 7).GetHashCode() == HashCode.Combine(1, 2, 3, 4, 5, 6, 7));
        Console.WriteLine((1, 2, 3, 4, 5, 6, 7, 8).GetHashCode() == HashCode.Combine(1, 2, 3, 4, 5, 6, 7, 8));
        Console.WriteLine((1, 2, 3, 4, 5, 6, 7, 8, 9).GetHashCode() ==
            HashCode.Combine(2, 3, 4, 5, 6, 7, HashCode.Combine(8, 9)));
        var left = (1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16);
        var skippedPrefix = (101, 102, 103, 104, 105, 106, 107, 108, 9, 10, 11, 12, 13, 14, 15, 16);
        Console.WriteLine(left.GetHashCode() == HashCode.Combine(9, 10, 11, 12, 13, 14, HashCode.Combine(15, 16)));
        Console.WriteLine(left.GetHashCode() == skippedPrefix.GetHashCode());
    }

    public static void TupleIndex()
    {
        ShowIndex(default(ValueTuple));
        ShowIndex(new ValueTuple<string?>(null));
        ShowIndex((1, 2, 3, 4, 5, 6, 7));
        ShowIndex((1, 2, 3, 4, 5, 6, 7, 8));
        ShowIndex((1, 2, 3, 4, 5, 6, 7, 8, 9));
        ShowIndex((1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16));
    }

    private static void ShowIndex(ITuple tuple)
    {
        Console.WriteLine(tuple.Length);
        for (int i = 0; i < tuple.Length; i++)
        {
            Console.WriteLine(Operand(tuple[i]));
        }
        Try("negative index", () => _ = tuple[-1]);
        Try("end index", () => _ = tuple[tuple.Length]);
        Try("minimum index", () => _ = tuple[int.MinValue]);
        Try("maximum index", () => _ = tuple[int.MaxValue]);
    }

    public static void IndexCopies()
    {
        var value = (new Cell(1), 2, 3, 4, 5, 6, 7, new Cell(8));
        ITuple view = value;
        CheckIndexCopies("first", view, 0);
        CheckIndexCopies("tail", view, 7);
        Console.WriteLine(value.Item1.Number);
        Console.WriteLine(value.Rest.Item1.Number);
    }

    private static void CheckIndexCopies(string label, ITuple tuple, int index)
    {
        Console.WriteLine(label);
        object first = tuple[index]!;
        object second = tuple[index]!;
        Console.WriteLine(ReferenceEquals(first, second));
        ((IAdjustable)first).Change(99);
        Console.WriteLine(((Cell)first).Number);
        Console.WriteLine(((Cell)second).Number);
        Console.WriteLine(((Cell)tuple[index]!).Number);
        var copy = (Cell)second;
        copy.Number = 42;
        Console.WriteLine(copy.Number);
        Console.WriteLine(((Cell)second).Number);
    }

    public static void TupleFormatting()
    {
        Console.WriteLine(default(ValueTuple).ToString());
        Console.WriteLine(new ValueTuple<string?>(null).ToString());
        Console.WriteLine((1, 2, 3, 4, 5, 6, 7).ToString());
        Console.WriteLine((1, 2, 3, 4, 5, 6, 7, 8).ToString());
        Console.WriteLine((1, 2, 3, 4, 5, 6, 7, (string?)null, 9).ToString());
        Console.WriteLine((1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16).ToString());
        Console.WriteLine(((1, 2), (string?)null, default(ValueTuple)).ToString());
    }

    public static void GuestFormatting()
    {
        var tuple = (new TextItem("first"), (string?)null, 3, 4, 5, 6, 7, new TextValue(8), new TextItem(null));
        Console.WriteLine(tuple.ToString());
        Console.WriteLine(((object)tuple).ToString());
    }

    public static void InvalidRestConstruction()
    {
        Try("integer rest", () => _ = new InvalidTail(1, 2, 3, 4, 5, 6, 7, 8));
        Try("guest ITuple rest", () => _ = new ValueTuple<int, int, int, int, int, int, int, PublicTail>(
            1, 2, 3, 4, 5, 6, 7, default));
    }

    public static void InvalidRestShape()
    {
        var invalid = default(InvalidTail);
        Console.WriteLine(invalid.ToString());
        ShowIndex(invalid);
        var guest = default(ValueTuple<int, int, int, int, int, int, int, PublicTail>);
        Console.WriteLine(guest.ToString());
        ShowIndex(guest);
    }

    public static void EmptyRestShape()
    {
        var empty = new EmptyTail(1, 2, 3, 4, 5, 6, 7, default);
        Console.WriteLine(empty.ToString());
        ShowIndex(empty);
        var nested = new ValueTuple<int, int, int, int, int, int, int, EmptyTail>(-7, -6, -5, -4, -3, -2, -1, empty);
        Console.WriteLine(nested.ToString());
        ShowIndex(nested);
    }

    public static void RestOperations()
    {
        var invalid = default(InvalidTail);
        var changedRest = invalid;
        changedRest.Rest = 1;
        Console.WriteLine(invalid.Equals(changedRest));
        Console.WriteLine(invalid.CompareTo(changedRest));
        Console.WriteLine(invalid.GetHashCode() == HashCode.Combine(0, 0, 0, 0, 0, 0, 0));
        var empty = new EmptyTail(1, 2, 3, 4, 5, 6, 7, default);
        Console.WriteLine(empty.Equals(empty));
        Console.WriteLine(empty.CompareTo(empty));
        Console.WriteLine(empty.GetHashCode() == HashCode.Combine(1, 2, 3, 4, 5, 6, 7, 0));
        CheckHash("invalid rest", invalid, HashCode.Combine(0, 0, 0, 0, 0, 0, 0));
        CheckHash("empty rest", empty, HashCode.Combine(13, 26, 39, 52, 65, 78, 91, 0));
        CheckEquality("invalid rest", invalid, changedRest);
        CheckEquality("empty rest", empty, empty);
        CheckOrdering("invalid rest", invalid, changedRest);
        CheckOrdering("empty rest", empty, empty);
    }

    public static void Factories()
    {
        Console.WriteLine(((ITuple)ValueTuple.Create()).Length);
        Console.WriteLine(ValueTuple.Create(1).Item1);
        Console.WriteLine(ValueTuple.Create(1, 2).Item2);
        Console.WriteLine(ValueTuple.Create(1, 2, 3).Item3);
        Console.WriteLine(ValueTuple.Create(1, 2, 3, 4).Item4);
        Console.WriteLine(ValueTuple.Create(1, 2, 3, 4, 5).Item5);
        Console.WriteLine(ValueTuple.Create(1, 2, 3, 4, 5, 6).Item6);
        Console.WriteLine(ValueTuple.Create(1, 2, 3, 4, 5, 6, 7).Item7);
        Console.WriteLine(ValueTuple.Create(1, 2, 3, 4, 5, 6, 7, 8).Rest.Item1);
        var cell = new Cell(9);
        var tuple = ValueTuple.Create(1, 2, 3, 4, 5, 6, 7, cell);
        cell.Number = 99;
        Console.WriteLine(tuple.Rest.Item1.Number);
        Console.WriteLine(cell.Number);
    }

    public static void NestedStructuralComparisons()
    {
        CheckNested("value", ((new[] { 1, 2 }, 9), "tag"), ((new[] { 1, 2 }, 9), "tag"),
            ((new[] { 1, 3 }, 9), "tag"));
        CheckNested("reference around value", Tuple.Create((new[] { 1, 2 }, 9), "tag"),
            Tuple.Create((new[] { 1, 2 }, 9), "tag"), Tuple.Create((new[] { 1, 3 }, 9), "tag"));
        CheckNested("value around reference", (Tuple.Create(new[] { 1, 2 }, 9), "tag"),
            (Tuple.Create(new[] { 1, 2 }, 9), "tag"), (Tuple.Create(new[] { 1, 3 }, 9), "tag"));
    }

    private static void CheckNested(string label, object left, object equal, object greater)
    {
        Console.WriteLine(label);
        Console.WriteLine(left.Equals(equal));
        var equality = StructuralComparisons.StructuralEqualityComparer;
        var ordering = StructuralComparisons.StructuralComparer;
        Console.WriteLine(equality.Equals(left, equal));
        Console.WriteLine(equality.Equals(left, greater));
        Console.WriteLine(equality.GetHashCode(left) == equality.GetHashCode(equal));
        Console.WriteLine(ordering.Compare(left, equal));
        Console.WriteLine(ordering.Compare(left, greater));
    }

    private static void Try(string label, Action action)
    {
        Console.WriteLine(label);
        try
        {
            action();
            Console.WriteLine("returned");
        }
        catch (ArgumentException exception)
        {
            Console.WriteLine(exception.GetType().Name + ":" + (exception.ParamName ?? "<null>"));
        }
        catch (Exception exception)
        {
            Console.WriteLine(exception.GetType().Name);
        }
    }

    private static string Operand(object? value) => value switch
    {
        null => "<null>",
        int number => "int:" + number,
        string text => "string:" + text,
        _ => "value:" + value.ToString(),
    };

    private sealed class RecordingComparer : IEqualityComparer, IComparer
    {
        bool IEqualityComparer.Equals(object? left, object? right)
        {
            Console.WriteLine("equals " + Operand(left) + " " + Operand(right));
            return left is int a && right is int b ? a % 10 == b % 10 : Operand(left) == Operand(right);
        }

        int IComparer.Compare(object? left, object? right)
        {
            Console.WriteLine("compare " + Operand(left) + " " + Operand(right));
            return left is int a && right is int b ? (b - a) * 3 : Operand(left) == Operand(right) ? 0 : 29;
        }

        int IEqualityComparer.GetHashCode(object value)
        {
            Console.WriteLine("hash " + Operand(value));
            return value is int number ? number * 13 : value == null ? 57 : 99;
        }
    }

    private readonly struct Key(int value) : IEquatable<Key>, IComparable<Key>
    {
        private readonly int number = value;

        public bool Equals(Key other)
        {
            Console.WriteLine("key equals " + number + " " + other.number);
            return number % 10 == other.number % 10;
        }

        public int CompareTo(Key other)
        {
            Console.WriteLine("key compare " + number + " " + other.number);
            return (number % 10 - other.number % 10) * 17;
        }

        public override bool Equals(object? other) => throw new InvalidOperationException("Expected typed key equality.");
        public override int GetHashCode()
        {
            Console.WriteLine("key hash " + number);
            return number % 10;
        }
    }

    private interface IAdjustable
    {
        void Change(int number);
    }

    private struct Cell(int number) : IAdjustable
    {
        public int Number = number;
        void IAdjustable.Change(int number) => Number = number;
    }

    private sealed class TextItem(string? text)
    {
        public override string ToString()
        {
            Console.WriteLine("reference ToString " + (text ?? "<null>"));
            return text!;
        }
    }

    private readonly struct TextValue(int number)
    {
        public override string ToString()
        {
            Console.WriteLine("struct ToString " + number);
            return "[" + number + "]";
        }
    }

    private readonly struct PublicTail : ITuple
    {
        int ITuple.Length => throw new InvalidOperationException("The public ITuple is an unflattened value.");
        object ITuple.this[int index] => throw new InvalidOperationException("The public ITuple is an unflattened value.");
        public override string ToString() => "guest-tail";
    }
}
