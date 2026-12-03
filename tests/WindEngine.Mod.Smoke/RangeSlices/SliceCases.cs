using System.Runtime.CompilerServices;

public static class SliceCases
{
    private static void Main(string[] arguments)
    {
        switch (arguments[0])
        {
            case nameof(Slicing): Slicing(); break;
            case nameof(Covariance): Covariance(); break;
            case nameof(StructCopies): StructCopies(); break;
            case nameof(IndexAndRange): IndexAndRange(); break;
            case nameof(Activations): Activations(); break;
            case nameof(Validation): Validation(); break;
            default: throw new ArgumentException(arguments[0]);
        }
    }

    public static void Slicing()
    {
        int[] data = [10, 20, 30, 40, 50];
        int begin = data.Length - 4;
        Index end = ^begin;
        int[] middle = data[begin..end];
        Require(middle.Length == 3 && middle[0] == 20 && middle[2] == 40, "middle");
        Require(data[end] == 50 && data[..^3][1] == 20 && data[^2..][0] == 40, "from end");
        int[] full = data[..];
        Require(full.Length == data.Length && !ReferenceEquals(full, data), "full copy");
        middle[0] = -1;
        Require(data[1] == 20, "source unchanged");
        Require(ReferenceEquals(data[2..2], Array.Empty<int>()), "empty exact type");
        Require(ReferenceEquals((new int[0])[..], Array.Empty<int>()), "empty source");
        Console.WriteLine("result=slicing");
    }

    public static void Covariance()
    {
        object[] words = new string[] { "one", "two", "three" };
        object[] middle = Slice(words, 1..^0);
        Require(middle is string[] && (string)middle[0] == "two", "covariant string copy");
        object[] empty = Slice(words, 1..1);
        Require(empty is string[] && empty.Length == 0 && !ReferenceEquals(empty, Array.Empty<string>()), "covariant empty");
        Require(!ReferenceEquals(empty, Slice(words, 1..1)), "fresh covariant empty");
        object[] child = new Node[] { new(23) };
        object[] result = Slice(child, ..);
        Require(result is Node[] && ReferenceEquals(child[0], result[0]) && ((Node)result[0]).Number == 23, "covariant guest copy");
        try { result[0] = new object(); throw new Exception("covariant store accepted"); }
        catch (ArrayTypeMismatchException) { }
        object[] jagged = new[] { new[] { "inside" } };
        Require(Slice(jagged, ..).GetType() == typeof(string[][]), "covariant jagged type");

        int[] alias = (int[])(object)new uint[] { 7, 0xffffffff };
        int[] aliasCopy = Slice(alias, 1..);
        Require(aliasCopy.GetType() == typeof(uint[]) && aliasCopy[0] == -1, "primitive array alias");
        Console.WriteLine("result=covariance");
    }

    public static void StructCopies()
    {
        Item[] source = new Item[3];
        source[1].Inner.Number = 11;
        source[1].Reference = new Node(7);
        Item[] copy = Slice(source, 1..^0);
        Require(copy.Length == 2 && copy[0].Inner.Number == 11 && copy[1].Inner.Number == 0, "struct data");
        Require(ReferenceEquals(copy[0].Reference, source[1].Reference), "shallow reference field");
        copy[0].Inner.Number = 19;
        Require(source[1].Inner.Number == 11 && copy[0].Inner.Number == 19, "independent nested value field");
        var modes = new[] { Mode.First, Mode.Second, Mode.First };
        Require(Slice(modes, 1..2)[0] == Mode.Second, "enum value");
        var optional = new Item?[] { new Item(), null };
        Require(Slice(optional, ..)[0].HasValue && !Slice(optional, ..)[1].HasValue, "nullable value");
        Console.WriteLine("result=struct copies");
    }

    public static void IndexAndRange()
    {
        Index fromStart = Index.FromStart(2);
        Index fromEnd = Index.FromEnd(1);
        Index constructor = new(1, true);
        Require(fromStart.Value == 2 && !fromStart.IsFromEnd && fromEnd.Value == 1 && fromEnd.IsFromEnd, "index properties");
        Require(fromEnd.GetOffset(0) == -1 && fromEnd.GetOffset(9) == 8 && constructor.Equals(fromEnd), "index offsets");
        Require(default(Index).Equals(Index.Start) && Index.End.GetOffset(9) == 9, "index endpoints");
        Range range = new(fromStart, fromEnd);
        var (offset, count) = range.GetOffsetAndLength(9);
        Require(offset == 2 && count == 6 && range.Start.Equals(fromStart) && range.End.Equals(fromEnd), "range offsets");
        Require(Range.StartAt(2).Equals(new Range(2, Index.End)) && Range.EndAt(2).Equals(new Range(Index.Start, 2)), "range factories");
        Require(Range.All.Equals(new Range(Index.Start, Index.End)) && default(Range).Equals(Range.EndAt(0)), "range defaults");
        object indexBox = constructor;
        object otherIndexBox = constructor;
        object rangeBox = range;
        Require(!ReferenceEquals(indexBox, otherIndexBox) && indexBox.GetType() == typeof(Index) && rangeBox.GetType() == typeof(Range), "boxed identity");
        Require(indexBox is Index && ((Index)indexBox).Equals(constructor) && rangeBox.Equals(range) && !rangeBox.Equals(indexBox), "boxed equality");
        Require(indexBox.ToString() == "^1" && rangeBox.ToString() == "2..^1" && rangeBox.GetHashCode() == range.GetHashCode(), "boxed methods");
        Console.WriteLine("result=index and range");
    }

    public static void Activations()
    {
        object boxed = RuntimeHelpers.GetUninitializedObject(typeof(Range));
        Require(boxed.GetType().IsValueType && ((Range)boxed).Equals(default(Range)), "uninitialized range");
        Require(Activator.CreateInstance(typeof(Index)) is Index index && index.Equals(default(Index)), "index activation by type");
        Require(Activator.CreateInstance<Range>().Equals(default(Range)), "generic range activation");

        var ranges = new Range[3];
        ranges[1] = ^1..;
        Range[] copy = ranges[1..];
        Require(copy[0].Start.IsFromEnd && copy[0].Start.Value == 1 && copy[1].Equals(default(Range)), "range array defaults");
        Require((new Index[1])[0].Equals(default(Index)), "index array default");
        Require(Equal(ranges[1], copy[0]) && !Equal(ranges[1], copy[1]) && boxed is IEquatable<Range>, "IEquatable dispatch");
        Console.WriteLine("result=activations");
    }

    public static void Validation()
    {
        int[] data = [1, 2, 3];
        try { _ = new Index(-1, true); throw new Exception("negative index accepted"); }
        catch (ArgumentOutOfRangeException ex) { Require(ex.ParamName == "value", "index parameter"); }
        try { _ = Slice<int>(null!, ..); throw new Exception("null array accepted"); }
        catch (ArgumentNullException ex) { Require(ex.ParamName == "array", "null parameter"); }
        try { _ = data[2..1]; throw new Exception("reversed bounds accepted"); }
        catch (ArgumentOutOfRangeException ex) { Require(ex.ParamName == "length", "reversed parameter"); }
        try { _ = data[0..^4]; throw new Exception("out-of-bounds end accepted"); }
        catch (ArgumentOutOfRangeException ex) { Require(ex.ParamName == "length", "from-end parameter"); }
        try { _ = data[4..4]; throw new Exception("out-of-bounds empty range accepted"); }
        catch (ArgumentOutOfRangeException ex) { Require(ex.ParamName == "length", "empty range parameter"); }
        try { _ = Range.StartAt(3).GetOffsetAndLength(2); throw new Exception("range offset accepted"); }
        catch (ArgumentOutOfRangeException ex) { Require(ex.ParamName == "length", "range offset parameter"); }
        Console.WriteLine("result=validation");
    }

    private static T[] Slice<T>(T[] data, Range range) => RuntimeHelpers.GetSubArray(data, range);

    private static bool Equal<T>(T left, T right) where T : IEquatable<T> => left.Equals(right);

    private static void Require(bool condition, string assertion)
    {
        if (!condition) throw new InvalidOperationException(assertion);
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
        public int Number;
    }

    private enum Mode : byte { First, Second }
}
